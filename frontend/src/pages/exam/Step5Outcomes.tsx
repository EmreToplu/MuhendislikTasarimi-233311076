import { useEffect, useRef, useState } from "react";
import { useNavigate } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { AutoOutcomeItem, Outcome, OutcomesData } from "../../api/types";
import { useConfirm, useToast } from "../../components/feedback";
import AutoMatchModal, { AutoMatchBanner, type AutoMatchStatus } from "./AutoMatchModal";
import { Alert, ErrorText, Modal, Spinner } from "../../components/ui";
import { AiDisclaimer, AI_DISABLED_TEXT, useAiStatus } from "../../components/yz";
import { assign, cycle, isLowConfidence, LOW_CONFIDENCE, manualLink, ordered, remove as removeLink, toDto, type LinkMap, type LinkMeta, type LinkRow } from "./outcomeLinks";
import { asPriority, priorityDot, priorityStyle, PRIORITY_COLORS, PRIORITY_TITLE, type Priority } from "../../lib/outcomePriority";
import { StepFooter, StepHeader, type StepProps } from "./ExamWizardPage";

// [YZ] 5. adım: önce soru seçilir, sonra o soruya çıktılar öncelikle atanır (1 en çok eşleşen, 2 ikinci, 3 diğer uyuşan).
export default function Step5Outcomes({ exam, onBack }: StepProps) {
  const navigate = useNavigate();
  const qc = useQueryClient();
  const ai = useAiStatus();
  const key = ["outcomes", exam.id];
  const data = useQuery({ queryKey: key, queryFn: () => api.get<OutcomesData>(`/exams/${exam.id}/outcomes`), staleTime: 0 });

  // kitapçık → soru no → çıktı id → bağlantı (kitapçıklarda soru sırası farklı olduğu için ayrı ayrı)
  const [maps, setMaps] = useState<LinkMap>({});
  const [warnOpen, setWarnOpen] = useState(false);              // [YZ] onaysız öneri uyarısı
  const [booklet, setBooklet] = useState("A");
  const [sel, setSel] = useState(1);                            // seçili soru
  // Kitapçıklar arası soru karşılıkları (Sınav ile Otomatik Eşleştir'den): kitapçık → (ilk kitapçık soru → o kitapçık soru)
  const [links, setLinks] = useState<Record<string, Record<number, number>> | null>(null);
  const [optionMaps, setOptionMaps] = useState<Record<string, Record<number, string>> | null>(null);
  // Sınav ile Otomatik Eşleştir: "hidden" = iş sürerken pencere kapatıldı; bileşen bağlı kalır, iş arka planda sürer
  const [auto, setAuto] = useState<"closed" | "open" | "hidden">("closed");
  const [autoStatus, setAutoStatus] = useState<AutoMatchStatus | null>(null);
  const autoOpen = auto === "open";
  const toast = useToast();
  // Pencere gizliyken iş biterse bildirim
  const wasBusy = useRef(false);
  useEffect(() => {
    const busyNow = !!autoStatus?.busy;
    if (wasBusy.current && !busyNow && auto === "hidden" && autoStatus?.last)
      (autoStatus.last.kind === "error" ? toast.error : toast.success)(autoStatus.last.text, 6000);
    wasBusy.current = busyNow;
  }, [autoStatus, auto, toast]);
  const map = maps[booklet] ?? {};
  const firstBooklet = data.data?.booklets?.[0] ?? "A";

  /**
   * Seçili kitapçıktaki bir sorunun bağlantılarını değiştirir. İlk kitapçıkta (A) yapılan değişiklik, karşılığı bilinen
   * diğer kitapçık sorularına da aynen yansır; diğer kitapçıklardaki değişiklik yalnızca o kitapçığı etkiler.
   */
  const update = (q: number, f: (row: LinkRow) => LinkRow) =>
    setMaps((all) => {
      const row = f(all[booklet]?.[q] ?? {});
      const next: LinkMap = { ...all, [booklet]: { ...(all[booklet] ?? {}), [q]: row } };
      if (booklet === firstBooklet && links)
        for (const [b, l] of Object.entries(links))
          if (l[q]) next[b] = { ...(next[b] ?? {}), [l[q]]: Object.fromEntries(Object.entries(row).map(([id, x]) => [id, { ...x }])) };
      return next;
    });
  const [code, setCode] = useState("");
  const [desc, setDesc] = useState("");
  const confirm = useConfirm();

  useEffect(() => {
    if (!data.data) return;
    const bks = data.data.booklets?.length ? data.data.booklets : ["A"];
    setBooklet((b) => (bks.includes(b) ? b : bks[0]));
    setMaps((prev) => {
      if (Object.keys(prev).length > 0) return prev; // ekrandaki seçimleri koru
      const all: LinkMap = {};
      bks.forEach((b) => (all[b] = {}));
      data.data.map.forEach((x) => {
        const b = x.booklet || "A";
        const row: LinkRow = {};
        if (x.links?.length)
          for (const l of x.links)
            row[l.outcomeId] = { priority: asPriority(l.priority ?? (l.relation === 0 ? 1 : 3)), source: l.source, approved: l.approved, rationale: l.rationale ?? "", confidence: l.confidence ?? null };
        else x.outcomeIds.forEach((id, i) => (row[id] = manualLink(asPriority(i + 1))));
        (all[b] ??= {})[x.questionNo] = row;
      });
      return all;
    });
    setLinks((prev) => prev ?? Object.fromEntries(Object.entries(data.data.links ?? {}).map(([b, l]) =>
      [b, Object.fromEntries(Object.entries(l).map(([a, o]) => [Number(a), o]))])));
  }, [data.data]);

  const refresh = () => qc.invalidateQueries({ queryKey: key });

  // [YZ] Yapay zekâ bir kez çalıştıysa ve sonuç henüz kaydedilmediyse öneriler sayfa açılınca geri yüklenir
  const applyRef = useRef<((items: AutoOutcomeItem[], om: Record<string, Record<number, string>>) => void) | null>(null);
  const restoredRef = useRef(false);
  const [restoredAt, setRestoredAt] = useState<string | null>(null);
  useEffect(() => {
    const am = data.data?.lastAutoMatch;
    if (restoredRef.current || !am || am.applied || Object.keys(maps).length === 0 || !applyRef.current) return;
    restoredRef.current = true;
    const om = Object.fromEntries(Object.entries(am.optionMaps ?? {}).map(([b, m]) => [b, Object.fromEntries(Object.entries(m).map(([q, v]) => [Number(q), v]))]));
    applyRef.current(am.result.items, om);
    setRestoredAt(am.at);
  }, [data.data, maps]);

  // Soru sayısı (klavye ile gezinmede de kullanılır)
  const bookletsAll = data.data?.booklets?.length ? data.data.booklets : ["A"];
  const countOf = (b: string) =>
    exam.method === "Mixed" && b !== bookletsAll[0] ? exam.mcQuestionCount ?? data.data?.questionCount ?? 0 : data.data?.questionCount ?? 0;
  const qCount = countOf(booklet);
  useEffect(() => setSel((s) => Math.min(Math.max(1, s), Math.max(1, qCount))), [qCount, booklet]);

  // Klavye: ←/→ soru değiştirir (yazı alanındayken ya da pencere açıkken değil)
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (autoOpen || warnOpen || e.altKey || e.ctrlKey || e.metaKey) return;
      const t = e.target as HTMLElement | null;
      if (t && (t.tagName === "INPUT" || t.tagName === "TEXTAREA" || t.tagName === "SELECT" || t.isContentEditable)) return;
      if (e.key === "ArrowRight") { e.preventDefault(); setSel((s) => Math.min(qCount, s + 1)); }
      else if (e.key === "ArrowLeft") { e.preventDefault(); setSel((s) => Math.max(1, s - 1)); }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [qCount, autoOpen, warnOpen]);

  const add = useMutation({
    mutationFn: () => api.post<Outcome>(`/courses/${exam.courseId}/outcomes`, { code, description: desc }),
    onSuccess: () => {
      setCode("");
      setDesc("");
      refresh();
    },
  });
  const remove = useMutation({
    mutationFn: (id: number) => api.del(`/courses/${exam.courseId}/outcomes/${id}`),
    onSuccess: (_r, id) => {
      setMaps((all) => Object.fromEntries(Object.entries(all).map(([b, m]) => [b,
        Object.fromEntries(Object.entries(m).map(([q, s]) => [q, removeLink(s, id)]))])));
      refresh();
    },
  });
  const save = useMutation({
    // approveAllHigh: güveni yüksek önerileri onaylayarak kaydeder; düşük güvenli sorular onay bekler halde kalır
    mutationFn: (approveAllHigh: boolean) => api.put(`/exams/${exam.id}/outcomes`, {
      map: Object.entries(maps).flatMap(([b, m]) =>
        Object.entries(m).map(([q, s]) => ({
          booklet: b, questionNo: Number(q), outcomeIds: Object.keys(s).map(Number),
          links: Object.entries(s).map(([id, l]) => toDto(Number(id), approveAllHigh && !Object.values(s).some(isLowConfidence) ? { ...l, approved: true } : l)),
        }))),
      links: links ?? undefined,
      optionMaps: optionMaps ?? undefined,
    }),
    onSuccess: async () => {
      await qc.invalidateQueries({ queryKey: ["exam", String(exam.id)] });
      qc.invalidateQueries({ queryKey: ["course", String(exam.courseId)] });
      navigate(`/sinav/${exam.id}/rapor`);
    },
  });

  if (data.isLoading) return <Spinner />;
  if (data.error) return <ErrorText error={data.error} />;
  const d = data.data!;
  const booklets = bookletsAll;
  const multi = booklets.length > 1;
  // [SINAV] Karmada açık uçlu sorular yalnızca ilk kitapçıkta eşleştirilir; diğer kitapçıklarda yalnızca ÇS soruları vardır
  const qsOf = (b: string) => Array.from({ length: countOf(b) }, (_, i) => i + 1);
  const questions = qsOf(booklet);
  const mappedIn = (b: string) => qsOf(b).filter((q) => Object.keys(maps[b]?.[q] ?? {}).length).length;
  const hasFirst = (row: LinkRow | undefined) => Object.values(row ?? {}).some((l) => l.priority === 1);
  const pending = Object.values(maps).reduce((a, m) => a + Object.values(m).reduce((c, o) => c + Object.values(o).filter((l) => !l.approved).length, 0), 0);
  // [YZ] Güveni düşük öneri bulunan sorular (kitapçık başına soru sayısı): toplu kabulde atlanır, tek tek onaylanmalıdır
  const lowQuestions = Object.values(maps).reduce((a, m) => a + Object.values(m).filter((o) => Object.values(o).some(isLowConfidence)).length, 0);
  /** Onay bekleyen yapay zekâ önerilerini kabul eder; güveni düşük sorular hariç (kaydetmek için yine "Kaydet ve Analizi Gör"). */
  const approveAll = (all: LinkMap): LinkMap => Object.fromEntries(Object.entries(all).map(([b, m]) =>
    [b, Object.fromEntries(Object.entries(m).map(([q, o]) => {
      const low = Object.values(o).some(isLowConfidence);
      return [q, low ? o : Object.fromEntries(Object.entries(o).map(([id, l]) => [id, { ...l, approved: true }]))];
    }))]));
  const approveAllPending = () => setMaps(approveAll);

  /** Gemini sonucunu seçimlere işler: her kitapçıktaki soruya Gemini'nin seçtiği çıktılar (öncekinin yerine). */
  applyRef.current = (items, om) => applyAuto(items, om);
  const applyAuto = (items: AutoOutcomeItem[], om: Record<string, Record<number, string>>) => {
    setOptionMaps(om);
    // Kitapçıklar arası soru karşılıklarını sakla (A'daki değişikliği diğer kitapçıklara yansıtmak ve rapordaki "Tümü" için)
    const first = booklets[0];
    const l: Record<string, Record<number, number>> = {};
    for (const it of items) {
      const a = it.booklet_mappings[first];
      if (!a) continue;
      for (const [b, q] of Object.entries(it.booklet_mappings)) if (b !== first) (l[b] ??= {})[a] = q;
    }
    setLinks(l);
    setMaps((all) => {
      const next = { ...all };
      for (const it of items)
        for (const [b, q] of Object.entries(it.booklet_mappings)) {
          if (!booklets.includes(b) || q < 1 || q > d.questionCount) continue;
          // YZ önerisi: kod sırası → öncelik (ilk 1, ikinci 2, kalanlar 3), gerekçeyle; öğretim elemanı onaylayana kadar "öneri"
          const row: LinkRow = {};
          it.outcome_ids.forEach((id, i) => {
            row[id] = { priority: asPriority(it.priorities?.[i] ?? i + 1), source: 1, approved: false, rationale: it.rationale ?? it.confidence_reason ?? "", confidence: it.confidence ?? null };
          });
          next[b] = { ...(next[b] ?? {}), [q]: row };
        }
      return next;
    });
  };
  const hasLinks = !!links && Object.values(links).some((l) => Object.keys(l).length > 0);

  const askRemove = async (o: Outcome) => {
    const ok = await confirm({ title: "Çıktı silinsin mi?", message: `"${o.code}" bu dersten kaldırılacak.`, confirmText: "Sil", tone: "danger" });
    if (ok) remove.mutate(o.id);
  };

  const canAdd = code.trim() !== "" && desc.trim() !== "" && !add.isPending;
  const unmapped = questions.filter((q) => !Object.keys(map[q] ?? {}).length);
  const withFirst = questions.filter((q) => hasFirst(map[q])).length;
  const otherIncomplete = booklets.filter((b) => b !== booklet && mappedIn(b) < qsOf(b).length);
  const outcomeOrder = d.outcomes.map((o) => o.id);
  const row = map[sel] ?? {};
  const rowPending = Object.values(row).some((l) => !l.approved);
  // [YZ] seçili soruda güveni düşük öneri varsa en düşük güven (yoksa null)
  const rowLow = Object.values(row).filter(isLowConfidence).reduce<number | null>((m, l) => (m == null || l.confidence! < m ? l.confidence! : m), null);
  const prevRow = sel > 1 ? map[sel - 1] ?? {} : {};
  // Çıktı başına kullanım (seçili kitapçıkta): kaç soru, kaçında 1. öncelik
  const usage = (id: number) => {
    let n = 0, first = 0;
    for (const q of questions) { const l = map[q]?.[id]; if (l) { n++; if (l.priority === 1) first++; } }
    return { n, first };
  };

  return (
    <div className="card p-6 sm:p-8">
      <StepHeader no={5} title="Öğrenme Çıktıları">
        Önce soruyu seçin, sonra <b className="text-stone-700">{d.courseCode}</b> dersinin öğrenme çıktılarını o soruya öncelik sırasıyla atayın.
        Çıktılar ders koduna kaydedilir; sonraki sınav ve dönemlerde hazır gelir.
      </StepHeader>

      <div className="mt-6 flex flex-wrap items-end justify-between gap-3">
        {/* Lejant */}
        <div data-tour="oncelik-lejant" className="flex flex-wrap items-center gap-x-4 gap-y-1 text-xs text-stone-600">
          {([1, 2, 3] as Priority[]).map((p) => (
            <span key={p} className="inline-flex items-center gap-1.5">
              <span className="inline-flex h-5 w-5 items-center justify-center rounded-full border text-[11px] font-semibold" style={priorityStyle(p)}>{p}</span>
              {p === 1 ? "En çok eşleşen (soruda bir tane)" : p === 2 ? "En çok uyuşan ikinci (bir tane)" : "Diğer uyuşan çıktılar"}
            </span>
          ))}
        </div>
        <button data-tour="otomatik-eslestir" className="btn-outline btn-sm gap-1.5" disabled={d.outcomes.length === 0 || !ai.enabled} onClick={() => setAuto("open")}
          title={!ai.enabled ? AI_DISABLED_TEXT : d.outcomes.length === 0 ? "Önce dersin öğrenme çıktılarını ekleyin" : "Sınav kitapçıklarını (Word ya da PDF) yükleyip soruları çıktılarla otomatik eşleştirin"}>
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-3.5 w-3.5 text-orange-500">
            <path d="M12 3l1.8 4.7L18.5 9.5l-4.7 1.8L12 16l-1.8-4.7L5.5 9.5l4.7-1.8L12 3zM19 15l.8 2.2L22 18l-2.2.8L19 21l-.8-2.2L16 18l2.2-.8L19 15z" />
          </svg>
          Sınav ile Otomatik Eşleştir
        </button>
      </div>

      {auto === "hidden" && autoStatus && (autoStatus.busy || autoStatus.last) && (
        <AutoMatchBanner status={autoStatus} onOpen={() => setAuto("open")} onDismiss={() => { setAuto("closed"); setAutoStatus(null); }} />
      )}

      {multi && (
        <div className="mt-4 flex flex-wrap items-center gap-3">
          <span className="text-sm font-medium text-stone-600">Kitapçık</span>
          <div className="inline-flex rounded-lg border border-stone-200 bg-stone-50 p-0.5" role="tablist" aria-label="Kitapçık seçimi">
            {booklets.map((b) => {
              const n = mappedIn(b);
              const active = b === booklet;
              return (
                <button key={b} role="tab" aria-selected={active} onClick={() => setBooklet(b)}
                  className={`flex items-center gap-2 rounded-md px-3 py-1.5 text-sm transition ${active ? "bg-white font-semibold text-stone-900 shadow-sm ring-1 ring-stone-200" : "text-stone-500 hover:text-stone-800"}`}>
                  {b}
                  <span className={`text-[11px] tabular-nums ${n === qsOf(b).length ? "text-emerald-600" : "text-stone-400"}`}>
                    {n}/{qsOf(b).length}
                  </span>
                </button>
              );
            })}
          </div>
          <span className="text-xs text-stone-400">
            {hasLinks
              ? booklet === booklets[0]
                ? `${booklets[0]} kitapçığındaki değişiklikler diğer kitapçıklardaki karşılık sorulara da uygulanır.`
                : `Bu kitapçıktaki değişiklikler yalnızca ${booklet} kitapçığını etkiler.`
              : "Kitapçıklarda soru sırası farklı olduğundan her kitapçık ayrı eşleştirilir."}
          </span>
        </div>
      )}

      <div className="mt-4 grid gap-5 lg:grid-cols-[minmax(0,1fr)_minmax(0,1.25fr)]">
        {/* Sol: soru ızgarası */}
        <div data-tour="soru-izgara" className="select-none">
          <div className="mb-2 flex items-center justify-between gap-2 text-xs text-stone-500">
            <span><b className="tabular-nums text-stone-800">{withFirst}</b> / {questions.length} soruya 1. öncelik verildi</span>
            <span className="text-stone-400">← / → ile soru değiştirin</span>
          </div>
          <div className="grid grid-cols-10 gap-1.5" role="listbox" aria-label={multi ? `${booklet} kitapçığı soruları` : "Sorular"}>
            {questions.map((q) => {
              const r = map[q] ?? {};
              const ids = ordered(r, outcomeOrder);
              const active = q === sel;
              const missing = !hasFirst(r);
              const pend = ids.some((id) => !r[id].approved);
              const low = ids.some((id) => isLowConfidence(r[id]));
              return (
                <button key={q} type="button" role="option" aria-selected={active}
                  aria-label={`${q}. soru${ids.length ? `, ${ids.length} çıktı` : ", eşleşmedi"}${missing ? ", 1. öncelik yok" : ""}${pend ? ", onay bekleyen öneri" : ""}${low ? ", yapay zekânın güveni düşük" : ""}`}
                  title={low ? "Yapay zekâ bu eşleştirmeden emin değil; kontrol edin" : undefined}
                  onClick={() => setSel(q)}
                  className={`relative flex h-11 min-w-0 flex-col items-center justify-center rounded-md text-xs font-medium tabular-nums transition
                    ${active ? "border-2 border-orange-500 text-stone-900" : `border ${pend ? "border-dashed border-stone-400" : "border-stone-200"} text-stone-600 hover:border-stone-400`}
                    ${missing ? "bg-yellow-50" : "bg-white"}`}>
                  {low && <span aria-hidden className="absolute -right-1 -top-1 flex h-4 w-4 items-center justify-center rounded-full bg-orange-500 text-[10px] font-bold text-white">!</span>}
                  <span>{q}</span>
                  <span className="mt-1 flex h-1.5 items-center gap-0.5">
                    {ids.slice(0, 4).map((id) => <span key={id} className="h-1.5 w-1.5 rounded-full" style={priorityDot(r[id].priority, !r[id].approved)} />)}
                    {ids.length > 4 && <span className="text-[8px] leading-none text-stone-400">+</span>}
                  </span>
                </button>
              );
            })}
          </div>
          <p className="mt-2 flex items-center gap-1.5 text-[11px] text-stone-400">
            <span className="inline-block h-3 w-3 rounded-sm border border-stone-200 bg-yellow-50" /> Sarı: 1. öncelik verilmemiş soru
            {pending > 0 && <><span className="ml-2 inline-block h-3 w-3 rounded-sm border border-dashed border-stone-400" /> Kesikli: onay bekleyen öneri</>}
            {lowQuestions > 0 && <><span className="ml-2 inline-flex h-3.5 w-3.5 items-center justify-center rounded-full bg-orange-500 text-[9px] font-bold text-white">!</span> Yapay zekânın güveni düşük (%{LOW_CONFIDENCE} altı)</>}
          </p>
        </div>

        {/* Sağ: seçili sorunun çıktıları */}
        <div data-tour="cikti-liste" className="rounded-xl border border-stone-200 bg-white p-4">
          <div className="flex flex-wrap items-baseline justify-between gap-2">
            <h3 className="font-semibold text-stone-900">{multi && `${booklet} kitapçığı · `}{sel}. soru</h3>
            <span className="text-xs text-stone-500">Tıklama: boş → en küçük boş öncelik; tekrar tıklama 1 → 2 → 3 → kaldır</span>
          </div>
          {rowLow != null && (
            <div className="mt-2"><Alert kind="warning">
              Yapay zekâ bu soruda emin değil (güven %{rowLow}). Soruyu okuyup çıktıları kontrol edin; gerekirse değiştirin. Bu öneri toplu kabule katılmaz.
            </Alert></div>
          )}
          {rowPending && (
            <div className="mt-2 flex flex-wrap items-center gap-2 text-xs text-orange-700">
              Bu sorudaki yapay zekâ önerisi onay bekliyor.
              <button className="btn-outline btn-sm" onClick={() => update(sel, (r) => Object.fromEntries(Object.entries(r).map(([id, l]) => [id, { ...l, approved: true }])))}>Bu soruda kabul et</button>
            </div>
          )}
          <div className="mt-3 space-y-1.5">
            {d.outcomes.map((o) => {
              const l: LinkMeta | undefined = row[o.id];
              const u = usage(o.id);
              const onCycle = () => update(sel, (r) => cycle(r, o.id));
              return (
                <div key={o.id} role="button" tabIndex={0} aria-pressed={!!l}
                  aria-label={`${o.code}${l ? `, ${l.priority}. öncelik` : ", atanmadı"}`}
                  onClick={onCycle}
                  onKeyDown={(e) => { if (e.key === "Enter" || e.key === " ") { e.preventDefault(); onCycle(); } }}
                  className={`group flex cursor-pointer items-start gap-3 rounded-lg border px-3 py-2 transition ${l ? "" : "border-stone-200 bg-white hover:border-stone-300 hover:bg-stone-50/60"}`}
                  style={l ? priorityStyle(l.priority, !l.approved) : undefined}
                  title={l ? `${PRIORITY_TITLE[l.priority]}${l.approved ? "" : " (yapay zekâ önerisi, onay bekliyor)"}` : "Tıklayarak öncelik verin"}>
                  <span className="mt-0.5 shrink-0 rounded-md bg-white/70 px-2 py-0.5 text-xs font-semibold text-stone-800 ring-1 ring-inset ring-stone-200">{o.code}</span>
                  <div className="min-w-0 flex-1">
                    <p className={`text-sm ${l ? "" : "text-stone-800"}`}>{o.description}</p>
                    <p className="mt-0.5 text-[11px] opacity-70">
                      {u.n} soru{u.first > 0 && ` · ${u.first}× 1. öncelik`}
                      {l && !l.approved && " · yapay zekâ önerisi"}
                      {l?.rationale && ` · Gerekçe: ${l.rationale}`}
                      {l && l.source === 1 && l.confidence != null && ` · Güven: %${l.confidence}`}
                    </p>
                  </div>
                  <div className="flex shrink-0 items-center gap-1" onClick={(e) => e.stopPropagation()}>
                    {([1, 2, 3] as Priority[]).map((p) => (
                      <button key={p} type="button" title={PRIORITY_TITLE[p]} aria-label={`${o.code} ${p}. öncelik`}
                        onClick={() => update(sel, (r) => (r[o.id]?.priority === p ? removeLink(r, o.id) : assign(r, o.id, p)))}
                        className="hidden h-6 w-6 items-center justify-center rounded border text-[11px] font-semibold opacity-40 sm:inline-flex transition hover:opacity-100 group-hover:opacity-80"
                        style={{ borderColor: PRIORITY_COLORS[p].border, color: PRIORITY_COLORS[p].text, background: "white" }}>
                        {p}
                      </button>
                    ))}
                    <span className="ml-1 inline-flex h-7 w-7 items-center justify-center rounded-full border text-xs font-bold tabular-nums"
                      style={l ? { ...priorityStyle(l.priority, !l.approved), background: "white" } : { borderColor: "#e7e5e4", borderStyle: "dashed", color: "#a8a29e" }}>
                      {l ? l.priority : ""}
                    </span>
                    <button title="Çıktıyı sil" aria-label={`${o.code} çıktısını sil`} className="ml-0.5 rounded-md p-1 text-stone-400 hover:bg-red-50 hover:text-red-600" onClick={() => askRemove(o)}>
                      <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4">
                        <path d="M4 7h16M10 11v6M14 11v6M5 7l1 12a2 2 0 0 0 2 2h8a2 2 0 0 0 2-2l1-12M9 7V4h6v3" />
                      </svg>
                    </button>
                  </div>
                </div>
              );
            })}

            {d.outcomes.length === 0 && (
              <div className="rounded-xl border border-stone-200 bg-stone-50/60 px-4 py-6 text-center text-sm text-stone-500">
                Bu ders için sistemde kayıtlı öğrenim çıktısı yok (bölüm kataloğunda da bulunamadı). İlk çıktıyı aşağıdan ekleyin.
              </div>
            )}

            {/* Yeni çıktı */}
            <form data-tour="yeni-cikti" className="flex flex-wrap items-center gap-2 rounded-lg border border-dashed border-stone-300 p-2"
              onSubmit={(e) => { e.preventDefault(); if (canAdd) add.mutate(); }}>
              <span className="px-1 text-sm font-medium text-stone-600">Yeni çıktı</span>
              <input className="input w-24" placeholder={`ÖÇ${d.outcomes.length + 1}`} value={code} onChange={(e) => setCode(e.target.value)} />
              <input className="input min-w-[10rem] flex-1" placeholder="Çıktının açıklaması (Enter ile ekleyin)" value={desc} onChange={(e) => setDesc(e.target.value)} />
              <button type="submit" className="btn-outline" disabled={!canAdd}>+ Ekle</button>
            </form>
            <ErrorText error={add.error || remove.error} />
          </div>

          <div data-tour="soru-gezinti" className="mt-4 flex flex-wrap items-center justify-between gap-2 border-t border-stone-100 pt-3">
            <div className="flex gap-1.5">
              <button className="btn-outline btn-sm" disabled={sel <= 1} onClick={() => setSel(sel - 1)}>← Önceki soru</button>
              <button className="btn-outline btn-sm" disabled={sel >= questions.length} onClick={() => setSel(sel + 1)}>Sonraki soru →</button>
            </div>
            <div className="flex gap-1.5">
              <button className="btn-outline btn-sm" disabled={sel <= 1 || Object.keys(prevRow).length === 0}
                title="Önceki sorunun çıktılarını ve önceliklerini bu soruya kopyalar"
                onClick={() => update(sel, () => Object.fromEntries(Object.entries(prevRow).map(([id, l]) => [id, { ...l, approved: true, source: l.source === 1 ? 2 : l.source }])))}>
                Önceki sorudan kopyala
              </button>
              <button className="btn-outline btn-sm" disabled={Object.keys(row).length === 0} onClick={() => update(sel, () => ({}))}>
                Bu sorunun önceliklerini temizle
              </button>
            </div>
          </div>
        </div>
      </div>

      <div className="mt-4 space-y-2">
        {d.outcomes.length > 0 && unmapped.length > 0 && (
          <Alert kind="info">{multi && <b>{booklet} kitapçığı: </b>}{unmapped.length} soru henüz bir çıktıyla eşleştirilmedi ({unmapped.slice(0, 10).join(", ")}{unmapped.length > 10 ? "…" : ""}).</Alert>
        )}
        {d.outcomes.length > 0 && multi && otherIncomplete.length > 0 && (
          <Alert kind="info">
            {otherIncomplete.map((b) => `${b} kitapçığında ${qsOf(b).length - mappedIn(b)} soru`).join(", ")} henüz eşleştirilmedi. Kitapçık sekmesinden geçebilirsiniz.
          </Alert>
        )}
        <ErrorText error={save.error} />
      </div>

      {(d.retired?.length ?? 0) > 0 && (
        <p className="mt-3 text-xs text-stone-500">
          Eski sürümlerde eşleşmiş çıktılar korunur (raporlarda eski sürüm gösterilir):{" "}
          {d.retired!.map((r) => `${r.code} v${r.version} (${r.booklet}: ${r.questions.join(", ")})`).join(" · ")}
        </p>
      )}
      {restoredAt && (
        <div className="mt-3"><Alert kind="info">
          {new Date(restoredAt).toLocaleString("tr-TR", { dateStyle: "short", timeStyle: "short" })} tarihli yapay zekâ eşleştirmesi geri yüklendi (henüz kaydedilmemişti).
        </Alert></div>
      )}
      {pending > 0 && (
        <div className="mt-3 flex flex-wrap items-center gap-3">
          <p className="text-xs text-orange-700">{pending} yapay zekâ önerisi onay bekliyor (kesikli çerçeveli). Çıktıya tıklayarak önceliği değiştirebilir ya da kabul edebilirsiniz.
            {lowQuestions > 0 && ` Güveni düşük ${lowQuestions} ${multi ? "kitapçık sorusu" : "soru"} (turuncu ünlemli) toplu kabule katılmaz; tek tek kontrol edip "Bu soruda kabul et" ile onaylayın.`}</p>
          <button className="btn-outline btn-sm" onClick={approveAllPending}>{lowQuestions > 0 ? "Güveni yüksek olanları kabul et" : "Tümünü kabul et"}</button>
        </div>
      )}
      {Object.values(maps).some((m) => Object.values(m).some((o) => Object.values(o).some((l) => l.source > 0))) && <AiDisclaimer className="mt-2" />}

      <Modal open={warnOpen} title="Onaylanmamış öneriler var" onClose={() => setWarnOpen(false)}
        footer={<>
          <button className="btn-outline" onClick={() => setWarnOpen(false)}>Geri dön</button>
          <button className="btn-primary" disabled={save.isPending} onClick={() => { setWarnOpen(false); save.mutate(true); }}>{lowQuestions > 0 ? "Güveni yüksek olanları onayla ve kaydet" : "Tümünü onayla ve kaydet"}</button>
        </>}>
        <p className="text-sm text-stone-700">{pending} yapay zekâ önerisi henüz onaylanmadı. Onaylanmamış öneriler raporda çıktı başarısına katılmaz. Onaylayıp kaydedebilir ya da geri dönüp tek tek inceleyebilirsiniz.</p>
        {lowQuestions > 0 && <p className="mt-2 text-sm text-orange-700">Güveni düşük {lowQuestions} {multi ? "kitapçık sorusu" : "soru"} onaylanmadan kaydedilir; bu soruları 5. adımda kontrol edip onaylamanız gerekir.</p>}
        <AiDisclaimer className="mt-2" />
      </Modal>

      {auto !== "closed" && (
        <AutoMatchModal exam={exam} outcomes={d.outcomes} examBooklets={booklets} questionCount={d.questionCount}
          hidden={auto === "hidden"} onHide={() => setAuto("hidden")} onStatus={setAutoStatus}
          saved={d.lastAutoMatch ?? null} onClose={() => { setAuto("closed"); setAutoStatus(null); }}
          onApply={(items, om) => { restoredRef.current = true; setRestoredAt(null); applyAuto(items, om); refresh(); }} />
      )}

      <StepFooter onBack={onBack}>
        <button className="btn-primary" disabled={d.outcomes.length === 0 || save.isPending}
          onClick={() => (pending > 0 ? setWarnOpen(true) : save.mutate(false))}>
          Kaydet ve Analizi Gör →
        </button>
      </StepFooter>
    </div>
  );
}
