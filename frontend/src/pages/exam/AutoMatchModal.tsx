import { useEffect, useMemo, useRef, useState, type DragEvent, type ReactNode } from "react";
import { useMutation, useQuery } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { SavedAutoMatch, AutoAiPairs, AutoBooklet, AutoOutcomeItem, AutoOutcomeResult, AutoPair, AutoParseResult, Exam, MasterQuestion, Outcome } from "../../api/types";
import { useToast } from "../../components/feedback";
import { Alert, ErrorDetails as ErrorBox } from "../../components/ui";
import { AiDisclaimer } from "../../components/yz";
import { AiModelNote, AiWaiting, formatElapsed, useElapsed } from "../../components/ai";
import { asPriority, priorityStyle, PRIORITY_TITLE } from "../../lib/outcomePriority";

/** [YZ] Sorudaki şeklin yapay zekâya nasıl gittiği */
const FIGURE_LABEL: Record<string, string> = { sent: "şekil gönderildi", pdf: "PDF gönderildi", unsupported: "şekil gönderilemedi" };
const FIGURE_TITLE: Record<string, string> = {
  sent: "Sorudaki şekil yapay zekâya görsel olarak gönderildi.",
  pdf: "Soru dosyası PDF olduğu için dosyanın kendisi gönderildi; yapay zekâ şekle PDF'te baktı.",
  unsupported: "Şekil gönderilemeyen bir biçimde (EMF/WMF/GIF gibi); eşleştirme yalnızca metinden yapıldı.",
};

/**
 * "Sınav ile Otomatik Eşleştir" penceresi — 3 adım:
 *  1) Word (.docx) ya da PDF kitapçıklarını yükle   2) kitapçıklar arası soru eşleştirme / çakışma çözümü
 *  3) benzersiz soruları tek Gemini isteğiyle öğrenme çıktılarına eşleştir → 5. adımdaki seçimlere işlenir.
 */
/** Pencerenin durumu: sayfadaki "arka planda sürüyor" şeridi için (pencere gizliyken de güncellenir). */
export interface AutoMatchStatus {
  /** Süren iş ("Sorular okunuyor" gibi); yoksa null */
  busy: string | null;
  /** Süren işin başladığı an (ms) */
  startedAt: number | null;
  /** Son biten işin sonucu */
  last: { kind: "ok" | "error"; text: string } | null;
}

interface Props {
  exam: Exam;
  /** Pencere gizli: bileşen bağlı kalır, süren istek ve sonucu kaybolmaz (sayfa kullanılabilir) */
  hidden?: boolean;
  /** İş sürerken kapatılınca çağrılır: pencere gizlenir, iş arka planda sürer */
  onHide?: () => void;
  onStatus?: (s: AutoMatchStatus) => void;
  outcomes: Outcome[];
  examBooklets: string[];
  questionCount: number;
  onClose: () => void;
  /** Son otomatik eşleştirme: varsa pencere sonuçla açılır, "Yeniden eşleştir" ile baştan başlanır */
  saved?: SavedAutoMatch | null;
  /** optionMaps: kitapçık → (soru no → ilk kitapçıktaki şık harfleri, ör. "CADB"); şık sırası farklı kitapçıklar için */
  onApply: (items: AutoOutcomeItem[], optionMaps: Record<string, Record<number, string>>) => void;
}

/** Dosya adı kitapçık harfiyle bitmeli: …_A.docx, …_B.pdf (tek kitapçıkta da …_A). */
const NAME_RULE = /_([A-D])\.(docx|pdf)$/i;
const isPdfFile = (name: string) => name.toLowerCase().endsWith(".pdf");
const letterOfFile = (f: File) => NAME_RULE.exec(f.name.trim())?.[1].toUpperCase() ?? null;
type Choice = "" | "ind" | `${number}`;

const fullText = (q: { stem: string; options: string[] }) =>
  q.options.length ? `${q.stem}\n${q.options.map((o, i) => `${String.fromCharCode(65 + i)}) ${o}`).join("\n")}` : q.stem;
const snippet = (q: { stem: string; options: string[] } | undefined, n = 70) => {
  const t = (q?.stem || q?.options.join(" · ") || "(metin okunamadı)").replace(/\s+/g, " ");
  return t.length > n ? t.slice(0, n) + "…" : t;
};

export default function AutoMatchModal({ exam, outcomes, examBooklets, questionCount, onClose, onApply, saved, hidden = false, onHide, onStatus }: Props) {
  const toast = useToast();
  const [last, setLast] = useState<AutoMatchStatus["last"]>(null);
  const failText = (e: unknown) => (e instanceof Error ? e.message : String(e));
  const [stage, setStage] = useState<1 | 2 | 3>(saved ? 3 : 1);
  const [files, setFiles] = useState<File[]>([]);
  const [fileError, setFileError] = useState<string | null>(null);
  const [over, setOver] = useState(false);

  const [parsed, setParsed] = useState<AutoParseResult | null>(null);
  const [letters, setLetters] = useState<Record<number, string>>({});
  const [pairs, setPairs] = useState<AutoPair[]>([]);
  const [choices, setChoices] = useState<Record<string, Choice>>({}); // `${key}:${no}` → seçim
  const [showMatched, setShowMatched] = useState(false);
  const [result, setResult] = useState<AutoOutcomeResult | null>(saved?.result ?? null);
  const [resultAt, setResultAt] = useState<string | null>(saved?.at ?? null);
  /** Saklanan sonucu bırakıp baştan eşleştirir (önceki sonuç yenisi gelene kadar kayıtlı kalır). */
  const restart = () => { setResult(null); setResultAt(null); setParsed(null); setStage(1); };

  // ---------------------------------------------------------------- 1) dosyalar
  // 1. adımda yüklenen soru dosyaları (sunucu belleğinde): varsa yeniden istenmez
  const stored = useQuery({
    queryKey: ["question-files", exam.id],
    queryFn: () => api.get<{ id: number; booklet: string; fileName: string; size: number }[]>(`/exams/${exam.id}/question-files`),
  });
  const storedFiles = (stored.data ?? []).filter((f) => examBooklets.includes(f.booklet));
  const useStored = files.length === 0 && storedFiles.length > 0;
  const addFiles = (list: FileList | File[]) => {
    const msgs: string[] = [];
    const next = [...files];
    for (const f of Array.from(list)) {
      if (!/\.(docx|pdf)$/i.test(f.name)) { msgs.push(`"${f.name}" eklenmedi: yalnızca Word (.docx) ya da PDF dosyaları kabul edilir.`); continue; }
      const l = letterOfFile(f);
      if (!l) { msgs.push(`"${f.name}" eklenmedi: dosya adı kitapçık harfiyle bitmelidir (ör. Vize_A.docx ya da Vize_A.pdf).`); continue; }
      if (!examBooklets.includes(l)) { msgs.push(`"${f.name}" eklenmedi: ${l} kitapçığı bu sınavın cevap anahtarında yok (kitapçıklar: ${examBooklets.join(", ")}).`); continue; }
      const same = next.findIndex((x) => letterOfFile(x) === l);
      if (same >= 0) { msgs.push(`${l} kitapçığı için "${next[same].name}" yerine "${f.name}" kullanılacak.`); next.splice(same, 1); }
      next.push(f);
    }
    next.sort((x, y) => (letterOfFile(x) ?? "").localeCompare(letterOfFile(y) ?? ""));
    setFileError(msgs.join(" ") || null);
    setFiles(next);
  };
  const onDrop = (e: DragEvent) => {
    e.preventDefault();
    setOver(false);
    if (e.dataTransfer.files?.length) addFiles(e.dataTransfer.files);
  };

  const parse = useMutation({
    mutationFn: () => {
      const fd = new FormData();
      files.forEach((f) => fd.append("files", f)); // dosya eklenmediyse sunucu 1. adımdaki dosyaları kullanır
      return api.post<AutoParseResult>(`/exams/${exam.id}/auto-match/parse`, fd);
    },
    onSuccess: (r) => {
      setParsed(r);
      setLetters(Object.fromEntries(r.booklets.map((b) => [b.key, b.letter ?? "A"])));
      setPairs(r.matched);
      setChoices({});
      setResult(null);
      outcome.reset();
      const single = r.booklets.length === 1;
      const clean = r.warnings.length === 0 && r.booklets.every((b) => b.warnings.length === 0);
      setStage(single && clean ? 3 : 2);
      setLast({ kind: "ok", text: single && clean
        ? "Sorular okundu. Öğrenme çıktılarıyla eşleştirmeyi pencerede başlatın."
        : `Sorular okundu (${r.booklets.length} kitapçık). Kitapçık eşleştirmesini pencerede kontrol edin.` });
    },
    onError: (e) => setLast({ kind: "error", text: `Sorular okunamadı: ${failText(e)}` }),
  });

  // ---------------------------------------------------------------- 2) kitapçıklar arası eşleştirme
  const booklets = parsed?.booklets ?? [];
  const ref = booklets[0];
  const others = booklets.slice(1);
  const letterOf = (key: number) => letters[key] ?? "?";

  const pairOf = (key: number, otherNo: number) => pairs.find((p) => p.otherKey === key && p.otherNo === otherNo);
  const refTaken = (key: number, refNo: number) => pairs.some((p) => p.otherKey === key && p.refNo === refNo);
  const unmatchedOf = (b: AutoBooklet) => b.questions.filter((q) => !pairOf(b.key, q.no));
  const unmatchedRefOf = (key: number) => (ref?.questions ?? []).filter((q) => !refTaken(key, q.no));
  const suggestionFor = (key: number, otherNo: number) =>
    parsed?.suggestions.find((s) => s.otherKey === key && s.otherNo === otherNo && !refTaken(key, s.refNo));

  const unresolved = others.flatMap((b) => unmatchedOf(b).filter((q) => !choices[`${b.key}:${q.no}`]).map((q) => ({ key: b.key, no: q.no })));
  const totalUnmatched = others.reduce((n, b) => n + unmatchedOf(b).length, 0);
  // Kitapçıklarda şık sırası farklı olabilir: eşleşen her sorunun şıkları metinden ilk kitapçığın harflerine bağlanır.
  // Rapordaki "Tümü" şık dağılımı bu karşılıkla toplanır. Yalnızca harfler saklanır ("CADB"; bulunamayan "?").
  const normOpt = (o: string) => o.toLocaleLowerCase("tr").replace(/\s+/g, " ").trim();
  const optionMaps = () => {
    const res: Record<string, Record<number, string>> = {};
    for (const p of pairs) {
      const a = ref?.questions.find((q) => q.no === p.refNo);
      const o = booklets.find((b) => b.key === p.otherKey)?.questions.find((q) => q.no === p.otherNo);
      if (!a || !o || o.options.length === 0 || a.options.length === 0) continue;
      const map = o.options.map((x) => {
        const j = a.options.findIndex((y) => normOpt(y) === normOpt(x));
        return j >= 0 ? String.fromCharCode(65 + j) : "?";
      }).join("");
      if (map.includes("?") && map.replace(/\?/g, "") === "") continue;
      (res[letterOf(p.otherKey)] ??= {})[p.otherNo] = map;
    }
    return res;
  };

  const choose = (key: number, otherNo: number, value: Choice) => {
    if (value === "" || value === "ind") {
      setChoices((c) => ({ ...c, [`${key}:${otherNo}`]: value }));
      return;
    }
    const refNo = Number(value);
    setPairs((ps) => [...ps.filter((p) => !(p.otherKey === key && (p.otherNo === otherNo || p.refNo === refNo))),
      { otherKey: key, refNo, otherNo, score: 0, method: "manual" }]);
    setChoices((c) => {
      const n = { ...c };
      delete n[`${key}:${otherNo}`];
      return n;
    });
  };
  const unlink = (p: AutoPair) => setPairs((ps) => ps.filter((x) => x !== p));
  const applySuggestions = () => {
    others.forEach((b) => unmatchedOf(b).forEach((q) => {
      if (choices[`${b.key}:${q.no}`]) return;
      const s = suggestionFor(b.key, q.no);
      if (s) setPairs((ps) => ps.some((x) => x.otherKey === b.key && (x.refNo === s.refNo || x.otherNo === s.otherNo)) ? ps : [...ps, { ...s, method: "suggested" }]);
    }));
  };
  const markRestIndependent = () =>
    setChoices((c) => ({ ...c, ...Object.fromEntries(unresolved.map((u) => [`${u.key}:${u.no}`, "ind" as Choice])) }));

  const [aiPairInfo, setAiPairInfo] = useState<{ model: string; notes: string[] } | null>(null);
  const aiPairs = useMutation({
    mutationFn: () => api.post<AutoAiPairs>(`/exams/${exam.id}/auto-match/ai-pairs`, {
      booklets: [
        { key: 0, questions: (ref?.questions ?? []).filter((q) => others.some((b) => !refTaken(b.key, q.no))) },
        ...others.map((b) => ({ key: b.key, questions: unmatchedOf(b).filter((q) => choices[`${b.key}:${q.no}`] !== "ind") })),
      ],
    }),
    onSuccess: (r) => {
      let added = 0;
      setPairs((ps) => {
        const next = [...ps];
        for (const p of r.pairs) {
          if (next.some((x) => x.otherKey === p.otherKey && (x.refNo === p.refNo || x.otherNo === p.otherNo))) continue;
          next.push(p);
          added++;
        }
        return next;
      });
      setAiPairInfo({ model: r.model, notes: r.notes });
      setLast({ kind: "ok", text: `Yapay zekâ ${r.pairs.length} kitapçık eşleşmesi önerdi. Pencerede kontrol edin.` });
      if (r.pairs.length === 0) toast.info(`${r.model} açıkta kalan sorular için eşleşme bulamadı. Elle eşleştirin ya da bağımsız işaretleyin.`, 5000);
      else toast.success(`${r.model} ${r.pairs.length} eşleşme önerdi; listede "Yapay zekâ" etiketiyle görünüyor. Kontrol edin.`, 5000);
      void added;
    },
  });

  // ---------------------------------------------------------------- 3) benzersiz sorular → ÖÇ
  const masters: MasterQuestion[] = useMemo(() => {
    if (!ref) return [];
    let id = 1;
    const list: MasterQuestion[] = [];
    for (const q of ref.questions) {
      const mappings: Record<string, number> = { [letterOf(ref.key)]: q.no };
      for (const b of others) {
        const p = pairs.find((x) => x.otherKey === b.key && x.refNo === q.no);
        if (p) mappings[letterOf(b.key)] = p.otherNo;
      }
      list.push({ id: id++, text: fullText(q), mappings });
    }
    for (const b of others)
      for (const q of b.questions)
        if (!pairOf(b.key, q.no) && choices[`${b.key}:${q.no}`] === "ind")
          list.push({ id: id++, text: fullText(q), mappings: { [letterOf(b.key)]: q.no } });
    return list;
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [ref, others, pairs, choices, letters]);

  const outcome = useMutation({
    mutationFn: () => api.post<AutoOutcomeResult>(`/exams/${exam.id}/auto-match/outcomes`, { questions: masters, optionMaps: optionMaps() }),
    onSuccess: (r) => {
      setResult(r);
      setResultAt(new Date().toISOString());
      onApply(r.items, optionMaps());
      const n = r.items.reduce((s, it) => s + Object.keys(it.booklet_mappings).length, 0);
      toast.success(`Eşleştirme tamamlandı (${r.model}): ${r.items.length} soru öğrenme çıktılarına bağlandı (${n} kitapçık sorusu işaretlendi).`, 5000);
      setLast({ kind: "ok", text: `Eşleştirme tamamlandı: ${r.items.length} soru öğrenme çıktılarına bağlandı ve bu sayfadaki seçimlere işlendi.` });
    },
    onError: (e) => setLast({ kind: "error", text: `Öğrenme çıktıları eşleştirilemedi: ${failText(e)}` }),
  });

  // İş sürerken pencere kapatılırsa gizlenir (bileşen bağlı kalır); iş arka planda sürer, sonuç kaybolmaz
  const busyLabel = parse.isPending ? "Sorular okunuyor" : aiPairs.isPending ? "Kitapçıklar yapay zekâyla eşleştiriliyor"
    : outcome.isPending ? "Sorular öğrenme çıktılarıyla eşleştiriliyor" : null;
  const busy = busyLabel != null;
  const aiPairSec = useElapsed(aiPairs.isPending);
  const parseSec = useElapsed(parse.isPending);
  const startedAt = useRef<number | null>(null);
  if (busy && startedAt.current == null) startedAt.current = Date.now();
  if (!busy) startedAt.current = null;
  useEffect(() => { if (busy) setLast(null); }, [busy]);
  useEffect(() => {
    onStatus?.({ busy: busyLabel, startedAt: startedAt.current, last });
  }, [busyLabel, last, onStatus]);
  const requestClose = () => { if (busy) onHide?.(); else onClose(); };
  useEffect(() => {
    if (hidden) return;
    const onKey = (e: KeyboardEvent) => { if (e.key === "Escape") requestClose(); };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  });

  const canGo2to3 = unresolved.length === 0;
  // [YZ] güveni düşük eşleşmeler (sunucunun eşiği; eski kayıtlarda 70)
  const lowLimit = result?.lowConfidence ?? 70;
  const isLow = (it: AutoOutcomeItem) => it.confidence != null && it.confidence < lowLimit;
  const lowCount = result?.items.filter(isLow).length ?? 0;
  const outcomeCodeCount = (code: string) => result?.items.filter((i) => i.matched_lo_codes.includes(code)).length ?? 0;
  const firstCount = (code: string) => result?.items.filter((i) => i.matched_lo_codes[0] === code).length ?? 0;

  return (
    <div className={`fixed inset-0 z-50 items-center justify-center bg-black/40 p-4 ${hidden ? "hidden" : "flex"}`} aria-hidden={hidden}>
      <div className="card flex max-h-[92vh] w-full max-w-3xl flex-col" role="dialog" aria-modal="true" aria-label="Sınav ile Otomatik Eşleştir">
        {/* Başlık + adım göstergesi */}
        <div className="border-b border-stone-200 px-6 pb-4 pt-5">
          <div className="flex items-start justify-between gap-4">
            <div>
              <h2 className="text-lg">Sınav ile Otomatik Eşleştir</h2>
              <p className="mt-0.5 text-sm text-stone-500">Sınav kitapçıklarını yükleyin; sorular öğrenme çıktılarıyla otomatik eşleştirilsin.</p>
            </div>
            <button className="rounded p-1 text-stone-500 hover:bg-stone-100 disabled:opacity-40" onClick={requestClose} disabled={busy && !onHide}
              aria-label={busy ? "Pencereyi kapat (işlem arka planda sürer)" : "Kapat"} title={busy ? "Pencereyi kapatın; işlem arka planda sürer ve 5. adımda durumu görünür." : "Kapat"}>✕</button>
          </div>
          <Stepper stage={stage} />
        </div>

        <div className="flex-1 overflow-y-auto px-6 py-5">
          {/* ------------------------------------------------ ADIM 1 */}
          {stage === 1 && (
            <div className="space-y-4">
              {useStored && (
                <div className="rounded-xl border border-orange-200 bg-orange-50/50 p-4">
                  <div className="text-sm font-semibold text-stone-900">1. adımda yüklenen soru dosyaları kullanılacak</div>
                  <ul className="mt-2 divide-y divide-orange-100 rounded-lg border border-orange-100 bg-white">
                    {storedFiles.map((f) => (
                      <li key={f.id} className="flex items-center gap-3 px-3 py-2">
                        <DocIcon pdf={isPdfFile(f.fileName)} />
                        <span className="min-w-0 flex-1 truncate text-sm text-stone-800">{f.fileName}</span>
                        <span className="shrink-0 rounded-md bg-orange-50 px-2 py-0.5 text-xs font-semibold text-orange-700">{f.booklet} kitapçığı</span>
                      </li>
                    ))}
                  </ul>
                  <p className="mt-2 text-xs text-stone-500">
                    "Soruları Oku" ile devam edin. Sorular sistemde okunur; yalnızca metni okunamayan (taranmış) PDF'ler yapay zekâya gider.
                    Başka dosya kullanmak isterseniz aşağıya Word ya da PDF dosyalarını bırakabilirsiniz.
                  </p>
                </div>
              )}
              <label
                onDragOver={(e) => { e.preventDefault(); setOver(true); }}
                onDragLeave={() => setOver(false)}
                onDrop={onDrop}
                className={`flex cursor-pointer flex-col items-center justify-center rounded-2xl border-2 border-dashed px-6 py-10 text-center transition ${
                  over ? "border-orange-400 bg-orange-50" : "border-stone-300 bg-stone-50/50 hover:border-orange-300 hover:bg-orange-50/40"}`}>
                <span className="flex h-12 w-12 items-center justify-center rounded-xl bg-white text-orange-500 shadow-sm ring-1 ring-stone-200">
                  <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-6 w-6">
                    <path d="M12 16V4m0 0-4 4m4-4 4 4M4 16v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-2" />
                  </svg>
                </span>
                <span className="mt-3 text-sm font-semibold text-stone-900">Word ya da PDF dosyalarını sürükleyip bırakın</span>
                <span className="mt-0.5 text-sm text-stone-500">ya da <span className="font-medium text-orange-600">göz atın</span> · .docx ya da .pdf · her kitapçık için bir dosya</span>
                <input type="file" accept=".docx,.pdf" multiple className="hidden"
                  onChange={(e) => { if (e.target.files) addFiles(e.target.files); e.target.value = ""; }} />
              </label>

              {files.length > 0 && (
                <ul className="divide-y divide-stone-100 rounded-xl border border-stone-200">
                  {files.map((f) => (
                    <li key={f.name + f.size} className="flex items-center gap-3 px-4 py-2.5">
                      <DocIcon pdf={isPdfFile(f.name)} />
                      <span className="min-w-0 flex-1 truncate text-sm text-stone-800">{f.name}</span>
                      <span className="shrink-0 rounded-md bg-orange-50 px-2 py-0.5 text-xs font-semibold text-orange-700">{letterOfFile(f)} kitapçığı</span>
                      <span className="text-xs tabular-nums text-stone-400">{(f.size / 1024).toFixed(0)} KB</span>
                      <button className="rounded p-1 text-stone-400 hover:bg-red-50 hover:text-red-600" aria-label={`${f.name} dosyasını kaldır`}
                        onClick={() => setFiles((fs) => fs.filter((x) => x !== f))}>✕</button>
                    </li>
                  ))}
                </ul>
              )}
              {fileError && <Alert kind="warning">{fileError}</Alert>}

              <div className="rounded-xl bg-stone-50 px-4 py-3 text-xs leading-relaxed text-stone-500">
                <b className="text-stone-700">Her kitapçığı ayrı bir Word ya da PDF dosyası olarak yükleyin;</b> tüm kitapçıklar tek dosyada olamaz.
                Dosya adı kitapçık harfiyle bitmelidir:{" "}
                {examBooklets.map((l, i) => <span key={l}>{i > 0 && ", "}<code className="rounded bg-white px-1">…_{l}.docx</code> / <code className="rounded bg-white px-1">…_{l}.pdf</code></span>)}
                {examBooklets.length > 1 ? <> (bu sınavın kitapçıkları: <b className="text-stone-700">{examBooklets.join(", ")}</b>).</> : "."}
                {examBooklets.length === 1 && <> Bu sınavda tek kitapçık var; dosya adı yine <b className="text-stone-700">_A.docx</b> ya da <b className="text-stone-700">_A.pdf</b> ile bitmelidir (ör. <code className="rounded bg-white px-1">Vize_A.docx</code>).</>}
                {" "}Sorular <b className="text-stone-700">1, 2, 3 …</b> diye numaralı olmalıdır.
                {examBooklets.length > 1 && (
                  <> Kitapçıklarda soruların ve şıkların sırası farklı olabilir; aynı soru metninden eşleştirilir.</>
                )}
              </div>
              <AiWaiting active={parse.isPending} hint="Pencereyi kapatabilirsiniz; işlem arka planda sürer, durumu 5. adımda görünür ve pencereyi oradan yeniden açabilirsiniz.">
                Sorular okunuyor… Word ve metin içeren PDF'ler sistemde okunur; yalnızca metni okunamayan PDF'ler yapay zekâya gider.
              </AiWaiting>
              <ErrorBox error={parse.error} />
            </div>
          )}

          {/* ------------------------------------------------ ADIM 2 */}
          {stage === 2 && parsed && (
            <div className="space-y-5">
              <section>
                <h3 className="text-sm font-semibold text-stone-900">Okunan kitapçıklar</h3>
                <p className="mt-0.5 text-xs text-stone-500">Kitapçık harfi dosya adından alındı.</p>
                <div className="mt-3 grid gap-3 sm:grid-cols-2">
                  {booklets.map((b) => (
                    <div key={b.key} className="rounded-xl border border-stone-200 p-3">
                      <div className="flex items-center gap-3">
                        <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-orange-50 text-base font-semibold text-orange-700 ring-1 ring-inset ring-orange-200/70"
                          aria-label={`${letterOf(b.key)} kitapçığı`}>{letterOf(b.key)}</span>
                        <div className="min-w-0 flex-1">
                          <div className="truncate text-sm font-medium text-stone-800" title={b.fileName}>{b.fileName}</div>
                          <div className="text-xs text-stone-500">
                            <span className={b.questions.length === questionCount ? "" : "font-medium text-amber-700"}>{b.questions.length} soru</span>
                            {b.questions.length !== questionCount && <> · cevap anahtarında {questionCount}</>}
                          </div>
                        </div>
                      </div>
                      {b.warnings.length > 0 && (
                        <ul className="mt-2 space-y-1">{b.warnings.map((w, i) => <li key={i} className="rounded-md bg-amber-50 px-2.5 py-1.5 text-xs text-amber-900">{w}</li>)}</ul>
                      )}
                    </div>
                  ))}
                </div>
                <div className="mt-3 space-y-2">
                  {parsed.warnings.map((w, i) => <Alert key={i} kind="warning">{w}</Alert>)}
                </div>
              </section>

              {others.length === 0 ? (
                <Alert kind="info">Tek kitapçık yüklendi; kitapçıklar arası eşleştirme gerekmiyor. Devam edebilirsiniz.</Alert>
              ) : (
                <>
                  <section className="rounded-xl border border-stone-200">
                    <button className="flex w-full items-center justify-between gap-3 px-4 py-3 text-left" onClick={() => setShowMatched((s) => !s)}>
                      <span className="flex items-center gap-2 text-sm">
                        <span className="flex h-5 w-5 items-center justify-center rounded-full bg-emerald-100 text-[11px] text-emerald-700">✓</span>
                        <b className="text-stone-900">{pairs.length}</b>
                        <span className="text-stone-600">soru kitapçıklar arasında eşleşti</span>
                      </span>
                      <span className="text-xs text-stone-400">{showMatched ? "Gizle ▲" : "Göster ▼"}</span>
                    </button>
                    {showMatched && (
                      <div className="max-h-64 overflow-y-auto border-t border-stone-100">
                        <table className="w-full text-sm">
                          <tbody className="divide-y divide-stone-100">
                            {[...pairs].sort((a, b) => a.otherKey - b.otherKey || a.refNo - b.refNo).map((p) => (
                              <tr key={`${p.otherKey}-${p.refNo}-${p.otherNo}`}>
                                <td className="whitespace-nowrap py-2 pl-4 pr-2 font-medium tabular-nums text-stone-800">
                                  {letterOf(0)}-{p.refNo} <span className="text-stone-300">↔</span> {letterOf(p.otherKey)}-{p.otherNo}
                                </td>
                                <td className="w-full max-w-0 truncate px-2 py-2 text-xs text-stone-500">{snippet(ref?.questions.find((q) => q.no === p.refNo), 90)}</td>
                                <td className="whitespace-nowrap px-2 py-2 text-right"><MethodBadge p={p} /></td>
                                <td className="py-2 pr-3 text-right">
                                  <button className="rounded px-1.5 text-xs text-stone-400 hover:bg-red-50 hover:text-red-600" title="Eşleşmeyi kaldır" onClick={() => unlink(p)}>✕</button>
                                </td>
                              </tr>
                            ))}
                          </tbody>
                        </table>
                      </div>
                    )}
                  </section>

                  {totalUnmatched > 0 ? (
                    <section>
                      <div className="flex flex-wrap items-end justify-between gap-2">
                        <div>
                          <h3 className="text-sm font-semibold text-stone-900">Açıkta kalan sorular</h3>
                          <p className="mt-0.5 text-xs text-stone-500">
                            Her soru için {letterOf(0)} kitapçığındaki karşılığını seçin ya da kitapçığa özel <b>bağımsız soru</b> olarak işaretleyin.
                          </p>
                        </div>
                        <div className="flex flex-wrap gap-2">
                          {parsed.suggestions.length > 0 && <button className="btn-outline btn-sm" onClick={applySuggestions}>Önerileri uygula</button>}
                          {parsed.geminiConfigured && (
                            <button className="btn-outline btn-sm" disabled={aiPairs.isPending} onClick={() => aiPairs.mutate()}>
                              {aiPairs.isPending ? `Gemini bakıyor… ${formatElapsed(aiPairSec)}` : "Yapay zekâ ile dene"}
                            </button>
                          )}
                          {unresolved.length > 0 && <button className="btn-outline btn-sm" onClick={markRestIndependent}>Kalanları bağımsız say</button>}
                        </div>
                      </div>
                      <ErrorBox error={aiPairs.error} />
                      {aiPairInfo && !aiPairs.isPending && <AiModelNote what="Kitapçık eşleştirmesinde" model={aiPairInfo.model} notes={aiPairInfo.notes} />}
                      <div className="mt-3 space-y-4">
                        {others.map((b) => {
                          const list = unmatchedOf(b);
                          if (list.length === 0) return null;
                          const freeRef = unmatchedRefOf(b.key);
                          return (
                            <div key={b.key} className="rounded-xl border border-stone-200">
                              <div className="flex items-center justify-between border-b border-stone-100 bg-stone-50/70 px-4 py-2 text-xs text-stone-600">
                                <span><b className="text-stone-800">{letterOf(b.key)} kitapçığı</b> · {list.length} soru açıkta</span>
                                {freeRef.length > 0 && <span>{letterOf(0)}'da karşılıksız: {freeRef.map((q) => q.no).join(", ")}</span>}
                              </div>
                              <ul className="divide-y divide-stone-100">
                                {list.map((q) => {
                                  const v = choices[`${b.key}:${q.no}`] ?? "";
                                  const sug = suggestionFor(b.key, q.no);
                                  return (
                                    <li key={q.no} className="grid gap-2 px-4 py-2.5 sm:grid-cols-[minmax(0,1fr)_15rem] sm:items-center">
                                      <div className="min-w-0">
                                        <div className="text-sm text-stone-800"><b className="tabular-nums">{letterOf(b.key)}-{q.no}</b> {!!q.figures && <span className="badge mr-1 bg-sky-50 text-sky-700" title="Soruda şekil var; eşleştirmede yapay zekâya görsel olarak gönderilir">şekil</span>}<span className="text-stone-600">{snippet(q, 110)}</span></div>
                                        {sug && v === "" && (
                                          <button className="mt-1 text-xs text-orange-700 hover:underline" onClick={() => choose(b.key, q.no, `${sug.refNo}`)}>
                                            Öneri: {letterOf(0)}-{sug.refNo} (%{Math.round(sug.score * 100)} benzer) — kullan
                                          </button>
                                        )}
                                      </div>
                                      <select className={`input py-1.5 text-sm ${v === "" ? "border-amber-300" : ""}`} value={v}
                                        aria-label={`${letterOf(b.key)}-${q.no} sorusunun karşılığı`}
                                        onChange={(e) => choose(b.key, q.no, e.target.value as Choice)}>
                                        <option value="">Seçin…</option>
                                        <option value="ind">Bağımsız soru (yalnızca {letterOf(b.key)})</option>
                                        {freeRef.length > 0 && (
                                          <optgroup label={`${letterOf(0)} kitapçığındaki karşılığı`}>
                                            {freeRef.map((r) => <option key={r.no} value={r.no}>{letterOf(0)}-{r.no} · {snippet(r, 40)}</option>)}
                                          </optgroup>
                                        )}
                                      </select>
                                    </li>
                                  );
                                })}
                              </ul>
                            </div>
                          );
                        })}
                      </div>
                    </section>
                  ) : (
                    <Alert kind="success">Tüm sorular kitapçıklar arasında eşleşti.</Alert>
                  )}
                  {(ref?.questions ?? []).some((q) => others.some((b) => !refTaken(b.key, q.no))) && unresolved.length === 0 && (
                    <p className="text-xs text-stone-500">
                      {letterOf(0)} kitapçığında diğer kitapçıkta karşılığı olmayan sorular yalnızca {letterOf(0)} kitapçığı için eşleştirilir.
                    </p>
                  )}
                </>
              )}
            </div>
          )}

          {/* ------------------------------------------------ ADIM 3 */}
          {stage === 3 && (parsed || result) && (
            <div className="space-y-4">
              {!result && parsed && (
                <>
                  <div className="grid gap-3 sm:grid-cols-3">
                    <Fact label="Benzersiz soru" value={masters.length} />
                    <Fact label="Kitapçık" value={booklets.map((b) => letterOf(b.key)).sort().join(", ")} />
                    <Fact label="Öğrenme çıktısı" value={outcomes.length} />
                  </div>
                  <p className="text-sm text-stone-600">
                    Tüm sorular ve dersin öğrenme çıktıları <b>tek istekte</b> Gemini'ye gönderilir; her soru ölçtüğü çıktıyla eşleştirilir — birden fazla çıktıyı ölçen sorulara <b>birden fazla</b> çıktı atanabilir.
                    Sonuç 5. adımdaki seçimlere işlenir, kaydetmeden önce düzeltebilirsiniz.
                  </p>
                  <div className="max-h-40 overflow-y-auto rounded-xl border border-stone-200 px-4 py-2">
                    {outcomes.map((o) => (
                      <div key={o.id} className="flex gap-2 py-1 text-sm">
                        <span className="shrink-0 rounded-md bg-orange-50 px-1.5 py-0.5 text-xs font-semibold text-orange-700">{o.code}</span>
                        <span className="text-stone-700">{o.description}</span>
                      </div>
                    ))}
                  </div>
                  {!parsed.geminiConfigured && (
                    <Alert kind="warning">
                      Gemini API anahtarı henüz tanımlı değil. Anahtarı sistem yöneticisi yönetim panelindeki Yapay zekâ sayfasından ekler.
                    </Alert>
                  )}
                  <AiWaiting active={outcome.isPending} hint="Pencereyi kapatabilirsiniz; işlem arka planda sürer, durumu 5. adımda görünür ve pencereyi oradan yeniden açabilirsiniz.">
                    Gemini soruları öğrenme çıktılarıyla eşleştiriyor… (genellikle 10–60 saniye)
                  </AiWaiting>
                  <ErrorBox error={outcome.error} />
                </>
              )}

              {result && (
                <>
                  {resultAt && (
                    <p className="text-xs text-stone-500">
                      Son eşleştirme: {new Date(resultAt).toLocaleString("tr-TR", { dateStyle: "short", timeStyle: "short" })}.
                      {" "}Sonuç saklanır; yeniden yapay zekâya göndermek için <b>Yeniden eşleştir</b>.
                    </p>
                  )}
                  <Alert kind="success">
                    <b>Eşleştirme başarılı.</b> {result.items.length} soru öğrenme çıktılarıyla eşleştirildi
                    {result.items.some((i) => i.matched_lo_codes.length > 1) && <> ({result.items.filter((i) => i.matched_lo_codes.length > 1).length} soru birden fazla çıktıyla)</>}
                    {" "}ve 5. adımdaki seçimlere işlendi.
                    Kontrol edip <b>Kaydet ve Analizi Gör</b> ile kaydedin.
                  </Alert>
                  <AiModelNote what="Bu eşleştirmede" model={result.model} notes={result.notes} />
                  {result.requestsUsed != null && <p className="text-xs text-stone-500">Bu eşleştirme {result.requestsUsed} yapay zekâ isteğiyle yapıldı (bir işlem için en fazla 5).</p>}
                  {lowCount > 0 && (
                    <Alert kind="warning">
                      <b>{lowCount} soruda yapay zekâ emin değil</b> (güven %{lowLimit} altı). Bu sorular aşağıda turuncu, 5. adımda turuncu ünlemle işaretlidir;
                      toplu kabule katılmaz, tek tek kontrol edip onaylayın.
                    </Alert>
                  )}
                  <AiDisclaimer />
                  {result.warnings.map((w, i) => <Alert key={i} kind="warning">{w}</Alert>)}
                  <div className="flex flex-wrap gap-2">
                    {outcomes.map((o) => (
                      <span key={o.id} className="inline-flex items-center gap-1.5 rounded-lg border border-stone-200 px-2.5 py-1 text-xs">
                        <b className="text-orange-700">{o.code}</b><span className="tabular-nums text-stone-500">{outcomeCodeCount(o.code)} soru{firstCount(o.code) > 0 && ` · ${firstCount(o.code)}× 1. öncelik`}</span>
                      </span>
                    ))}
                  </div>
                  <p className="flex flex-wrap items-center gap-x-3 gap-y-1 text-xs text-stone-500">
                    {([1, 2, 3] as const).map((p) => (
                      <span key={p} className="inline-flex items-center gap-1">
                        <span className="inline-block h-3 w-3 rounded-sm border" style={priorityStyle(p)} />{PRIORITY_TITLE[p]}
                      </span>
                    ))}
                  </p>
                  <div className="max-h-80 overflow-y-auto rounded-xl border border-stone-200">
                    <table className="w-full text-sm">
                      <thead className="sticky top-0 bg-stone-50 text-left text-xs text-stone-500">
                        <tr><th className="px-4 py-2 font-medium">Soru</th><th className="px-2 py-2 font-medium">Çıktı</th><th className="px-2 py-2 font-medium" title="Yapay zekânın 1. öncelikli çıktıya güveni">Güven</th><th className="px-2 py-2 pr-4 font-medium">Gerekçe</th></tr>
                      </thead>
                      <tbody className="divide-y divide-stone-100">
                        {result.items.map((it) => (
                          <tr key={it.master_question_id} className={`align-top ${isLow(it) ? "bg-orange-50" : ""}`}>
                            <td className="whitespace-nowrap px-4 py-2 font-medium tabular-nums text-stone-800">
                              {Object.entries(it.booklet_mappings).sort().map(([b, n]) => `${b}-${n}`).join(" · ")}
                            </td>
                            <td className="px-2 py-2">
                              <div className="flex flex-wrap gap-1">
                                {it.matched_lo_codes.map((c, ci) => {
                                  // [YZ] kod sırası → öncelik (ilk 1, ikinci 2, kalanlar 3)
                                  const p = asPriority(it.priorities?.[ci] ?? ci + 1);
                                  return <span key={c} title={PRIORITY_TITLE[p]} style={priorityStyle(p)} className="inline-flex items-center gap-1 whitespace-nowrap rounded-md border px-1.5 py-0.5 text-xs font-semibold">{c}<span className="text-[10px] opacity-70">{p}</span></span>;
                                })}
                              </div>
                            </td>
                            <td className={`whitespace-nowrap px-2 py-2 text-xs tabular-nums ${isLow(it) ? "font-semibold text-orange-700" : "text-stone-600"}`}>
                              {it.confidence != null ? `%${it.confidence}` : "—"}
                              {it.figure && <div className="mt-0.5 font-normal text-stone-500" title={FIGURE_TITLE[it.figure]}>{FIGURE_LABEL[it.figure]}</div>}
                            </td>
                            <td className="px-2 py-2 pr-4 text-xs text-stone-600">{it.confidence_reason}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                </>
              )}
            </div>
          )}
        </div>

        {/* Alt çubuk */}
        <div className="flex items-center justify-between gap-2 border-t border-stone-200 px-6 py-3">
          <div>
            {stage === 2 && <button className="btn-outline" onClick={() => setStage(1)}>← Dosyalar</button>}
            {stage === 3 && !result && <button className="btn-outline" disabled={outcome.isPending} onClick={() => setStage(2)}>← Kitapçıklar</button>}
          </div>
          <div className="flex items-center gap-2">
            {stage === 2 && unresolved.length > 0 && <span className="text-xs text-amber-700">{unresolved.length} soru için seçim yapın</span>}
            {stage === 1 && (
              <button className="btn-primary" disabled={(files.length === 0 && !useStored) || parse.isPending} onClick={() => parse.mutate()}>
                {parse.isPending ? `Okunuyor… ${formatElapsed(parseSec)}` : "Soruları Oku →"}
              </button>
            )}
            {stage === 2 && (
              <button className="btn-primary" disabled={!canGo2to3} onClick={() => setStage(3)}>Eşleştirmeyi Onayla →</button>
            )}
            {stage === 3 && !result && (
              <button className="btn-primary" disabled={outcome.isPending || masters.length === 0} onClick={() => outcome.mutate()}>
                {outcome.isPending ? "Eşleştiriliyor…" : outcome.isError ? "Tekrar Dene" : "Öğrenme Çıktılarını Eşleştir"}
              </button>
            )}
            {stage === 3 && result && <button className="btn-outline" onClick={restart}>Yeniden eşleştir</button>}
            {stage === 3 && result && <button className="btn-primary" onClick={onClose}>Tamam</button>}
          </div>
        </div>
      </div>
    </div>
  );
}

function Stepper({ stage }: { stage: number }) {
  const steps = ["Dosyalar", "Kitapçık eşleştirme", "Öğrenme çıktıları"];
  return (
    <ol className="mt-4 flex items-center gap-2 text-xs">
      {steps.map((t, i) => {
        const n = i + 1;
        const done = n < stage, active = n === stage;
        return (
          <li key={t} className="flex flex-1 items-center gap-2">
            <span className={`flex h-6 w-6 shrink-0 items-center justify-center rounded-full text-[11px] font-semibold ${
              done ? "bg-emerald-500 text-white" : active ? "bg-orange-500 text-white" : "bg-stone-100 text-stone-400"}`}>{done ? "✓" : n}</span>
            <span className={`whitespace-nowrap ${active ? "font-semibold text-stone-900" : `hidden sm:inline ${done ? "text-stone-600" : "text-stone-400"}`}`}>{t}</span>
            {n < steps.length && <span className={`h-px flex-1 ${done ? "bg-emerald-300" : "bg-stone-200"}`} />}
          </li>
        );
      })}
    </ol>
  );
}

function Fact({ label, value }: { label: string; value: ReactNode }) {
  return (
    <div className="rounded-xl border border-stone-200 px-4 py-2.5">
      <div className="text-xs text-stone-500">{label}</div>
      <div className="mt-0.5 text-lg font-semibold tabular-nums text-stone-900">{value}</div>
    </div>
  );
}

function MethodBadge({ p }: { p: AutoPair }) {
  const m: Record<AutoPair["method"], [string, string]> = {
    exact: ["Birebir", "bg-emerald-50 text-emerald-700"],
    similar: [`%${Math.round(p.score * 100)} benzer`, "bg-sky-50 text-sky-700"],
    suggested: ["Öneri", "bg-amber-50 text-amber-800"],
    ai: ["Yapay zekâ", "bg-violet-50 text-violet-700"],
    manual: ["Elle", "bg-stone-100 text-stone-600"],
  };
  const [t, c] = m[p.method];
  return <span className={`rounded-full px-2 py-0.5 text-[11px] font-medium ${c}`}>{t}</span>;
}

function DocIcon({ pdf = false }: { pdf?: boolean }) {
  const c = pdf ? "#dc2626" : "#2563eb";
  return (
    <svg width="28" height="28" viewBox="0 0 40 40" aria-hidden className="shrink-0">
      <path d="M10 3h14l9 9v23a2 2 0 0 1-2 2H10a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2Z" fill="#fff" stroke={c} strokeWidth="1.6" />
      <path d="M24 3v7a2 2 0 0 0 2 2h7" fill="none" stroke={c} strokeWidth="1.6" />
      <rect x="4" y="22" width="24" height="11" rx="2" fill={c} />
      <text x="16" y="30" textAnchor="middle" fontSize="7" fontWeight="700" fill="#fff" fontFamily="Inter, sans-serif">{pdf ? "PDF" : "DOCX"}</text>
    </svg>
  );
}

/** Pencere gizliyken 5. adımda görünen şerit: süren iş ve geçen süre ya da son sonuç; pencereyi yeniden açma düğmesi. */
export function AutoMatchBanner({ status, onOpen, onDismiss }: { status: AutoMatchStatus; onOpen: () => void; onDismiss: () => void }) {
  const [now, setNow] = useState(Date.now());
  useEffect(() => {
    if (!status.busy) return;
    const t = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(t);
  }, [status.busy]);
  const sec = status.startedAt ? Math.max(0, Math.floor((now - status.startedAt) / 1000)) : 0;
  const tone = status.busy ? "border-orange-200 bg-orange-50 text-orange-900"
    : status.last?.kind === "error" ? "border-red-200 bg-red-50 text-red-800" : "border-emerald-200 bg-emerald-50 text-emerald-900";
  return (
    <div className={`mt-4 flex flex-wrap items-center gap-3 rounded-xl border px-4 py-3 text-sm ${tone}`} role="status" aria-live="polite">
      {status.busy
        ? <span className="h-4 w-4 shrink-0 animate-spin rounded-full border-2 border-orange-300 border-t-orange-600" />
        : <span className="text-base leading-none">{status.last?.kind === "error" ? "!" : "✓"}</span>}
      <div className="min-w-0 flex-1">
        <div className="font-medium">
          Sınav ile Otomatik Eşleştir: {status.busy ? `${status.busy}…` : status.last?.text ?? "işlem bitti."}
          {status.busy && <span className="ml-2 tabular-nums font-semibold text-orange-700">{formatElapsed(sec)}</span>}
        </div>
        {status.busy && (
          <div className="mt-0.5 text-xs text-orange-800/80">
            İşlem arka planda sürüyor; bu sırada sayfayı kullanabilirsiniz. Bittiğinde burada ve bildirimle haber verilir.
          </div>
        )}
      </div>
      <button className="btn-outline btn-sm bg-white" onClick={onOpen}>Pencereyi aç</button>
      {!status.busy && <button className="rounded p-1 opacity-60 hover:opacity-100" onClick={onDismiss} aria-label="Şeridi kapat">✕</button>}
    </div>
  );
}
