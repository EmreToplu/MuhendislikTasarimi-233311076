import { useEffect, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { AnswerKeyData, BookletKey } from "../../api/types";
import { useConfirm, useToast } from "../../components/feedback";
import { Alert, ErrorText, Spinner } from "../../components/ui";
import { fmt, parseNum } from "../../lib/labels";
import { StepFooter, StepHeader, type StepProps } from "./ExamWizardPage";
import { useDraft } from "./draft";
import AiKeyPanel, { type AiKeyApplied } from "./AiKeyPanel"; // [YZ]
import OpticalPickModal from "./OpticalPickModal";

/** Desteklenen şıklar: en fazla 8 (A–H) */
const LETTERS = ["A", "B", "C", "D", "E", "F", "G", "H"];
const detectCount = (texts: string[]) => {
  const max = Math.max(-1, ...texts.flatMap((s) => s.split("").map((c) => LETTERS.indexOf(c.toUpperCase()))));
  return max < 0 ? 0 : Math.max(2, max + 1);
};
const BOOKLETS = ["A", "B", "C", "D"];

export default function Step2AnswerKey(props: StepProps) {
  const { exam } = props;
  const data = useQuery({
    queryKey: ["answer-key", exam.id],
    queryFn: () => api.get<AnswerKeyData>(`/exams/${exam.id}/answer-key`),
  });
  if (data.isLoading) return <Spinner />;
  if (data.error) return <ErrorText error={data.error} />;
  return exam.method !== "OpenEnded"
    ? <McAnswerKey {...props} data={data.data!} />
    : <OpenEndedQuestions {...props} data={data.data!} />;
}

// ===================================================================== Çoktan seçmeli

const resize = (arr: string[], n: number) => Array.from({ length: n }, (_, i) => arr[i] ?? "");

interface McDraft {
  totalPoints: string;
  questionCount: number;
  bookletCount: number;
  keys: BookletKey[];
  active: string;
  /** İptal olarak işaretlenen sorular: "A-3" */
  cancelled: string[];
  /** Şık sayısı (2–8) */
  choiceCount?: number;
  /** [SINAV] Çoktan seçmeli soru puanı: eşit dağıt (varsayılan) ya da soru başına puan */
  pointMode?: "equal" | "custom";
  qPoints?: string[];
  /** [SINAV] Karma: açık uçlu soru sayısı ve puanları */
  openCount?: number;
  openPoints?: string[];
  /** [YZ] Anahtar YZ önizlemesinden onaylanarak aktarıldı */
  aiApproved?: boolean;
}

const eq = (total: number, n: number) => Array.from({ length: n }, () => String(Math.round((total / Math.max(1, n)) * 10000) / 10000));

function McAnswerKey({ exam, data, onDone, onBack }: StepProps & { data: AnswerKeyData }) {
  const qc = useQueryClient();
  const toast = useToast();
  const confirm = useConfirm();
  const isMixed = exam.method === "Mixed";
  const [d, setD, clearDraft] = useDraft<McDraft>(`${exam.id}:answer-key`, () => ({
    // Karmada questionCount = çoktan seçmeli soru sayısı (K), totalPoints = çoktan seçmeli toplam puan; açık uçlu ayrı
    totalPoints: isMixed
      ? String(data.questionPoints.length ? Math.round(data.questionPoints.slice(0, data.mcQuestionCount ?? 0).reduce((a, b) => a + b, 0) * 100) / 100 || 50 : 50)
      : String(data.totalPoints || 100),
    questionCount: isMixed ? (data.mcQuestionCount || data.detectedQuestionCount || 20) : (data.questionCount || data.detectedQuestionCount || 20),
    pointMode: (() => {
      const k = isMixed ? (data.mcQuestionCount ?? 0) : data.questionCount;
      const pts = isMixed ? data.questionPoints.slice(0, k) : data.questionPoints;
      return pts.length === k && k > 0 && pts.some((x) => Math.abs(x - pts[0]) > 1e-9) ? "custom" as const : "equal" as const;
    })(),
    qPoints: (() => {
      const k = isMixed ? (data.mcQuestionCount ?? 0) : data.questionCount;
      const pts = isMixed ? data.questionPoints.slice(0, k) : data.questionPoints;
      return pts.length === k ? pts.map(String) : [];
    })(),
    openCount: isMixed ? Math.max(1, data.questionCount - (data.mcQuestionCount ?? 0)) || 2 : 0,
    openPoints: isMixed && data.questionPoints.length > (data.mcQuestionCount ?? 0)
      ? data.questionPoints.slice(data.mcQuestionCount ?? 0).map(String)
      : isMixed ? ["25", "25"] : [],
    bookletCount: Math.max(1, data.bookletCount),
    keys: data.keys,
    active: "A",
    cancelled: data.keys.flatMap((k) => k.answers.map((a, i) => (a.length > 1 || a === "*" || a === REMOVED ? `${k.booklet}-${i}` : null)).filter(Boolean) as string[]),
    choiceCount: data.detectedChoiceCount || 5,
  }));
  const set = (patch: Partial<McDraft>) => setD((p) => ({ ...p, ...patch }));
  const choiceCount = d.choiceCount ?? (data.detectedChoiceCount || 5);
  const choices = LETTERS.slice(0, choiceCount);

  /** Şık sayısı azalınca artık olmayan şıkları anahtardan temizle */
  const changeChoiceCount = (n: number) =>
    setD((p) => {
      const allowed = LETTERS.slice(0, n);
      const keys = p.keys.map((k) => ({ ...k, answers: k.answers.map((a) => (a === "*" || a === REMOVED ? a : a.split("").filter((c) => allowed.includes(c)).join(""))) }));
      return { ...p, choiceCount: n, keys };
    });

  // Kitapçık / soru sayısı değişince anahtar dizilerini uyarla
  useEffect(() => {
    setD((p) => {
      const keys = BOOKLETS.slice(0, p.bookletCount).map((b) => ({
        booklet: b,
        answers: resize(p.keys.find((k) => k.booklet === b)?.answers ?? [], p.questionCount),
      }));
      const same = JSON.stringify(keys) === JSON.stringify(p.keys);
      const active = BOOKLETS.indexOf(p.active) >= p.bookletCount ? "A" : p.active;
      return same && active === p.active ? p : { ...p, keys, active };
    });
  }, [d.bookletCount, d.questionCount, setD]);

  // [SINAV] Soru başına puan kutuları soru sayısına, açık uçlu puanlar açık uçlu soru sayısına uyar
  useEffect(() => {
    setD((p) => {
      const q = p.qPoints ?? [];
      const o = p.openPoints ?? [];
      const wantO = isMixed ? (p.openCount ?? 0) : 0;
      if (q.length === p.questionCount && o.length === wantO) return p;
      return {
        ...p,
        qPoints: Array.from({ length: p.questionCount }, (_, i) => q[i] ?? ""),
        openPoints: Array.from({ length: wantO }, (_, i) => o[i] ?? ""),
      };
    });
  }, [d.questionCount, d.openCount, isMixed, setD]);

  /** "Optikten Seç": pencerede seçilen (ya da otomatik bulunan) anahtar satırlarını forma doldurur. */
  const [pickOpen, setPickOpen] = useState(false);
  const fillFromOptical = async (ok: BookletKey[]) => {
    setPickOpen(false);
    if (ok.length === 0) return;
    const optQ = Math.max(...ok.map((k) => k.answers.length));
    const bc = Math.min(4, Math.max(1, ok.length));

    const notes: string[] = [];
    if (bc !== d.bookletCount)
      notes.push(`Optik dosyada ${bc} kitapçık var, siz ${d.bookletCount} kitapçık seçmişsiniz. Onaylarsanız kitapçık sayısı ${bc} olacak.`);
    if (optQ !== d.questionCount)
      notes.push(`Optik dosyada ${optQ} soru var, siz ${d.questionCount} soru girmişsiniz. Onaylarsanız soru sayısı ${optQ} olacak.`);
    const anyFilled = d.keys.some((k) => k.answers.some((a) => a !== ""));
    if (anyFilled) notes.push("Cevap anahtarında yaptığınız seçimler optikteki cevaplarla değiştirilecek.");

    if (notes.length > 0) {
      const go = await confirm({
        title: "Optikteki cevap anahtarı kullanılsın mı?",
        message: <ul className="list-disc space-y-1.5 pl-5">{notes.map((n) => <li key={n}>{n}</li>)}</ul>,
        confirmText: "Evet, optikten doldur",
      });
      if (!go) return;
    }

    set({
      questionCount: optQ,
      bookletCount: bc,
      choiceCount: Math.max(choiceCount, detectCount(ok.flatMap((k) => k.answers))),
      keys: BOOKLETS.slice(0, bc).map((b, i) => ({
        booklet: b,
        answers: resize((ok.find((k) => k.booklet === b) ?? ok[i])?.answers ?? [], optQ),
      })),
      cancelled: [],
    });
    toast.info(`Optikteki ${ok.length} cevap anahtarı forma dolduruldu. Kontrol edip gerekirse düzenleyin.`, 15000);
  };

  const setAnswer = (q: number, value: string) =>
    setD((p) => ({ ...p, keys: p.keys.map((k) => (k.booklet === p.active ? { ...k, answers: k.answers.map((a, i) => (i === q ? value : a)) } : k)) }));

  const toggleCancelled = (q: number, on: boolean) =>
    setD((p) => {
      const id = `${p.active}-${q}`;
      const cancelled = on ? [...p.cancelled, id] : p.cancelled.filter((x) => x !== id);
      // İptal: soru değerlendirme dışı ("-"); iptal kaldırılınca tek doğru şık seçilir
      const keys = p.keys.map((k) => (k.booklet === p.active
        ? { ...k, answers: k.answers.map((a, i) => (i !== q ? a : on ? REMOVED : a === "*" || a === REMOVED ? "" : a.slice(0, 1))) }
        : k));
      return { ...p, cancelled, keys };
    });

  const current = d.keys.find((k) => k.booklet === d.active) ?? d.keys[0];
  const missing = d.keys.flatMap((k) => k.answers.map((a, i) => (a === "" ? `${k.booklet}${i + 1}` : null)).filter(Boolean));
  const tp = parseNum(d.totalPoints);

  // [SINAV] Soru başına puan (çoktan seçmeli): eşit dağıt (varsayılan) ya da soru başına; karmada açık uçlu puanlar da
  const custom = (d.pointMode ?? "equal") === "custom";
  const qNums = (d.qPoints ?? []).map(parseNum);
  const qSum = qNums.reduce<number>((a, b) => a + (b ?? 0), 0);
  const qOk = !custom || (qNums.length === d.questionCount && qNums.every((n) => n !== null && n > 0) && tp !== null && Math.abs(qSum - tp) < 0.05);
  const openNums = (d.openPoints ?? []).map(parseNum);
  const openSum = openNums.reduce<number>((a, b) => a + (b ?? 0), 0);
  const openOk = !isMixed || ((d.openCount ?? 0) >= 1 && openNums.length === d.openCount && openNums.every((n) => n !== null && n > 0));
  const pointsOk = qOk && openOk;
  const equalPts = tp && d.questionCount ? Math.round((tp / d.questionCount) * 100) / 100 : 0;

  /** [YZ] Onaylanan YZ önizlemesini anahtar alanlarına aktarır; kaydederken keySource="ai", approved=true gönderilir. */
  const applyAi = (res: AiKeyApplied[]) => {
    const qc2 = Math.max(1, ...res.map((b) => b.answers.length));
    const bc = Math.min(4, Math.max(d.bookletCount, ...res.map((b) => BOOKLETS.indexOf(b.booklet) + 1)));
    const first = res[0]?.points ?? [];
    const sum = first.length > 0 && first.every((x) => x !== null) ? first.reduce<number>((a, x) => a + (x ?? 0), 0) : null;
    setD((p) => ({
      ...p, questionCount: qc2, bookletCount: bc, aiApproved: true,
      totalPoints: sum !== null && sum > 0 ? String(sum) : p.totalPoints,
      choiceCount: Math.max(p.choiceCount ?? 5, detectCount(res.flatMap((b) => b.answers))),
      keys: BOOKLETS.slice(0, bc).map((b) => ({
        booklet: b,
        answers: resize(res.find((r) => r.booklet === b)?.answers ?? p.keys.find((k) => k.booklet === b)?.answers ?? [], qc2),
      })),
    }));
    toast.info("YZ anahtarı forma aktarıldı. Kontrol edip kaydedin.", 10000);
  };

  const save = useMutation({
    mutationFn: () => {
      const mcPts = custom ? qNums.map((n) => n ?? 0) : Array.from({ length: d.questionCount }, () => (tp ?? 0) / d.questionCount);
      if (isMixed)
        return api.put(`/exams/${exam.id}/answer-key`, {
          totalPoints: Math.round((mcPts.reduce((a, b) => a + b, 0) + openSum) * 100) / 100,
          questionCount: d.questionCount + (d.openCount ?? 0), mcQuestionCount: d.questionCount,
          bookletCount: d.bookletCount, keys: d.keys, questionPoints: [...mcPts, ...openNums.map((n) => n ?? 0)],
          ...(d.aiApproved ? { keySource: "ai", approved: true } : {}), // [YZ]
        });
      return api.put(`/exams/${exam.id}/answer-key`, {
        totalPoints: tp, questionCount: d.questionCount, bookletCount: d.bookletCount, keys: d.keys,
        questionPoints: custom ? qNums.map((n) => n ?? 0) : null,
        ...(d.aiApproved ? { keySource: "ai", approved: true } : {}), // [YZ]
      });
    },
    onSuccess: async () => {
      clearDraft();
      qc.removeQueries({ queryKey: ["answer-key", exam.id] });
      qc.removeQueries({ queryKey: ["matching", exam.id] });
      qc.removeQueries({ queryKey: ["grades", exam.id] });
      await onDone();
    },
  });

  return (
    <div className="card p-6 sm:p-8">
      {pickOpen && <OpticalPickModal examId={exam.id} onApply={fillFromOptical} onClose={() => setPickOpen(false)} />}
      <StepHeader no={2} title="Cevap Anahtarı"
        actions={
          <button data-tour="optikten-sec" className="btn-gold" onClick={() => setPickOpen(true)}
            title={data.opticalKeys.length === 0 ? "Optik dosyada otomatik bulunan anahtar satırı yok; pencereden elle seçin" : "Optik satırlarından cevap anahtarını seçin"}>
            <svg viewBox="0 0 20 20" fill="currentColor" className="h-4 w-4"><path d="M10.75 3a.75.75 0 0 0-1.5 0v8.19L6.53 8.47a.75.75 0 0 0-1.06 1.06l4 4a.75.75 0 0 0 1.06 0l4-4a.75.75 0 1 0-1.06-1.06l-2.72 2.72V3ZM3.5 14.75a.75.75 0 0 0-1.5 0v.5A2.75 2.75 0 0 0 4.75 18h10.5A2.75 2.75 0 0 0 18 15.25v-.5a.75.75 0 0 0-1.5 0v.5c0 .69-.56 1.25-1.25 1.25H4.75c-.69 0-1.25-.56-1.25-1.25v-.5Z" /></svg>
            Optikten Seç
          </button>
        }>
        {isMixed
          ? "Karma sınav: ilk sorular çoktan seçmelidir (optikten); kalan sorular açık uçludur ve puanları 4. adımda elle girilir. Çoktan seçmeli kısım için her kitapçığın doğru şıklarını işaretleyin."
          : "Her kitapçık için doğru şıkları işaretleyin. İptal edilen soru değerlendirme dışı kalır ve puanı kalan sorulara dağıtılır; istenirse iptal soruda birden fazla şık doğru kabul edilebilir ya da soru herkese doğru sayılabilir."}
      </StepHeader>

      <div className="mt-6 grid max-w-3xl grid-cols-2 gap-4 sm:grid-cols-4">
        <div>
          <label className="label">{isMixed ? "Çoktan seçmeli toplam puan" : "Toplam puan"}</label>
          <input className="input" value={d.totalPoints} onChange={(e) => set({ totalPoints: e.target.value })} inputMode="decimal" />
        </div>
        <div>
          <label className="label">{isMixed ? "Çoktan seçmeli soru sayısı" : "Soru sayısı"}</label>
          <input className="input" type="number" min={1} max={200} value={d.questionCount}
            onChange={(e) => set({ questionCount: Math.max(1, Math.min(200, Number(e.target.value) || 1)) })} />
        </div>
        <div>
          <label className="label">Kitapçık sayısı</label>
          <select className="input" value={d.bookletCount} onChange={(e) => set({ bookletCount: Number(e.target.value) })}>
            {[1, 2, 3, 4].map((n) => <option key={n} value={n}>{n} ({BOOKLETS.slice(0, n).join(", ")})</option>)}
          </select>
        </div>
        <div>
          <label className="label" title="Optik dosyadaki işaretlemelere göre otomatik belirlenir">Şık sayısı</label>
          <select className="input" value={choiceCount} onChange={(e) => changeChoiceCount(Number(e.target.value))}>
            {[2, 3, 4, 5, 6, 7, 8].map((n) => <option key={n} value={n}>{n} (A–{LETTERS[n - 1]})</option>)}
          </select>
        </div>
      </div>
      {tp !== null && tp > 0 && !custom && (
        <p className="mt-2 text-xs text-stone-500">Soru başına {fmt(tp / d.questionCount)} puan · Yanlış doğruyu götürmez.</p>
      )}

      {/* [SINAV] Soru başına puan: eşit dağıt (varsayılan) ya da soru başına gir */}
      <div className="mt-5 rounded-2xl border border-stone-200 p-4">
        <div className="flex flex-wrap items-center gap-2">
          <span className="text-sm font-semibold text-stone-800">Çoktan seçmeli soru puanları</span>
          <div className="inline-flex rounded-lg border border-stone-200 bg-stone-50 p-0.5 text-xs">
            {([["equal", "Eşit dağıt"], ["custom", "Soru başına puan gir"]] as const).map(([v, t]) => (
              <button key={v} type="button" onClick={() => set(v === "custom" && (d.qPoints ?? []).every((x) => x === "") ? { pointMode: v, qPoints: eq(tp ?? 0, d.questionCount) } : { pointMode: v })}
                className={`rounded-md px-3 py-1.5 font-medium transition ${(d.pointMode ?? "equal") === v ? "bg-white text-stone-900 shadow-sm" : "text-stone-500 hover:text-stone-800"}`}>{t}</button>
            ))}
          </div>
          {custom && (
            <>
              <button type="button" className="btn-outline btn-sm" onClick={() => set({ qPoints: eq(tp ?? 0, d.questionCount) })}>Eşit dağıt</button>
              <span className={`text-sm ${qOk ? "text-emerald-700" : "text-amber-700"}`}>Toplam: <b>{fmt(qSum)}</b> / {fmt(tp)} puan{qOk ? " ✓" : " — toplam puana eşit olmalı"}</span>
            </>
          )}
        </div>
        {!custom ? (
          <p className="mt-2 text-xs text-stone-500">Her soru {fmt(equalPts)} puan. Soruların puanları farklıysa “Soru başına puan gir”i seçin; toplam, {isMixed ? "çoktan seçmeli toplam puana" : "toplam puana"} eşit olmalıdır.</p>
        ) : (
          <>
            <p className="mt-2 text-xs text-stone-500">Puanlar ilk (A) kitapçığın soru numaralarına göredir. Diğer kitapçıklarda bir sorunun puanı, A kitapçığındaki karşılığından gelir (5. adımdaki “Sınav ile Otomatik Eşleştir” karşılıkları); karşılık bilinmiyorsa puanlar eşit olmalıdır.</p>
            <div className="mt-3 grid grid-cols-3 gap-2 sm:grid-cols-6 lg:grid-cols-10">
              {(d.qPoints ?? []).map((p, i) => (
                <div key={i}>
                  <label className="mb-0.5 block text-[11px] font-medium text-stone-500">{i + 1}. soru</label>
                  <input className="input h-9 px-2 text-center" inputMode="decimal" value={p}
                    onChange={(e) => setD((x) => ({ ...x, qPoints: (x.qPoints ?? []).map((y, j) => (j === i ? e.target.value : y)) }))} />
                </div>
              ))}
            </div>
          </>
        )}
        {(data.pointWarnings ?? []).map((w) => <div key={w} className="mt-3"><Alert kind="warning">{w}</Alert></div>)}
      </div>

      {/* [SINAV] Karma: açık uçlu sorular ve puanları */}
      {isMixed && (
        <div className="mt-5 rounded-2xl border border-stone-200 p-4">
          <div className="flex flex-wrap items-end gap-4">
            <div className="w-44">
              <label className="label">Açık uçlu soru sayısı</label>
              <input className="input" type="number" min={1} max={50} value={d.openCount ?? 0}
                onChange={(e) => set({ openCount: Math.max(1, Math.min(50, Number(e.target.value) || 1)) })} />
            </div>
            <p className="pb-2 text-sm text-stone-600">
              Sorular {d.questionCount + 1}. sorudan başlar. Açık uçlu toplam <b>{fmt(openSum)}</b> puan · Sınav toplamı <b>{fmt((custom ? qSum : tp ?? 0) + openSum)}</b> puan
            </p>
          </div>
          <div className="mt-3 grid grid-cols-2 gap-3 sm:grid-cols-4 lg:grid-cols-6">
            {(d.openPoints ?? []).map((p, i) => (
              <div key={i}>
                <label className="label">{d.questionCount + i + 1}. soru (puan)</label>
                <input className="input" inputMode="decimal" value={p}
                  onChange={(e) => setD((x) => ({ ...x, openPoints: (x.openPoints ?? []).map((y, j) => (j === i ? e.target.value : y)) }))} />
              </div>
            ))}
          </div>
        </div>
      )}

      {/* Kitapçık seçimi: seçili kitapçık turuncu */}
      <div data-tour="kitapcik" className="mt-8 flex flex-wrap items-center gap-2">
        {d.keys.map((k) => {
          const empty = k.answers.filter((a) => a === "").length;
          const on = d.active === k.booklet;
          return (
            <button key={k.booklet} onClick={() => set({ active: k.booklet })}
              className={`inline-flex items-center gap-2 rounded-full border px-4 py-2 text-sm font-medium transition ${
                on ? "border-orange-500 bg-orange-500 text-white shadow-sm" : "border-stone-200 bg-white text-stone-600 hover:border-orange-300 hover:text-stone-900"
              }`}>
              {k.booklet} Kitapçığı
              {empty > 0
                ? <span className={`rounded-full px-1.5 text-xs ${on ? "bg-white/25" : "bg-amber-100 text-amber-800"}`}>{empty} boş</span>
                : <span className={`text-xs ${on ? "text-white" : "text-emerald-600"}`}>✓</span>}
            </button>
          );
        })}
      </div>

      {/* [YZ] */}
      <div className="mt-6 space-y-2">
        {data.aiSourced && !data.approvedAt && !d.aiApproved && (
          <Alert kind="warning">Bu sınavın cevap anahtarı yapay zekâdan geldi ve henüz onaylanmadı. Onaylanana kadar 3. adıma geçilemez.</Alert>
        )}
        <AiKeyPanel examId={exam.id} fileCount={data.questionFiles?.length ?? 0} multipleChoice onApprove={applyAi} />
      </div>

      {current && (
        <div className="mt-4 rounded-2xl border border-stone-200 p-4">
          <QuickEntry key={`${d.active}-${current.answers.join(",")}`} answers={current.answers} choices={choices}
            onApply={(arr) => setD((p) => ({ ...p, keys: p.keys.map((k) => (k.booklet === p.active ? { ...k, answers: resize(arr, p.questionCount) } : k)) }))} />
          {/* İki sütun, yukarıdan aşağı: sol 1…⌈n/2⌉, sağ sonrası (ör. 50 soruda 1–25 ve 26–50) */}
          <div className="mt-3 grid gap-x-8 gap-y-1 md:grid-flow-col md:grid-cols-2"
            style={{ gridTemplateRows: `repeat(${Math.max(1, Math.ceil(current.answers.length / 2))}, auto)` }}>
            {current.answers.map((a, i) => (
              <QuestionRow key={`${d.active}-${i}`} no={i + 1} value={a} choices={choices}
                cancelled={d.cancelled.includes(`${d.active}-${i}`) || a.length > 1 || a === "*" || a === REMOVED}
                onCancel={(on) => toggleCancelled(i, on)}
                onChange={(v) => setAnswer(i, v)} />
            ))}
          </div>
        </div>
      )}

      <div className="mt-5 space-y-2">
        {missing.length > 0 && (
          <Alert kind="info">{missing.length} soru için doğru cevap seçilmedi ({missing.slice(0, 8).join(", ")}{missing.length > 8 ? "…" : ""}).</Alert>
        )}
        {d.keys.map((k) => ({ b: k.booklet, n: k.answers.filter((x) => x === REMOVED).length, all: k.answers.length })).filter((x) => x.n > 0).map((x) => (
          <Alert key={x.b} kind="info">
            {d.bookletCount > 1 ? `${x.b} kitapçığında ` : ""}{x.n} soru iptal: sınav {x.all - x.n} soru üzerinden puanlanır (iptal sorunun puanı kalan sorulara dağıtılır).
          </Alert>
        ))}
        <ErrorText error={save.error} />
      </div>

      <StepFooter onBack={onBack}>
        <button className="btn-primary" disabled={missing.length > 0 || !tp || tp <= 0 || !pointsOk || save.isPending} onClick={async () => {
          // Doğrulamalar geçti; kaydetmeden önce son onay
          const ok = await confirm({
            title: "Cevap anahtarını kaydet",
            message: "Tüm öğrenciler bu anahtara göre puanlanacak. Anahtarda hata olmadığından emin misiniz?",
            confirmText: "Evet, kaydet",
            cancelText: "Kontrol edeyim",
          });
          if (ok) save.mutate();
        }}>
          Kaydet ve İlerle →
        </button>
      </StepFooter>
    </div>
  );
}

/** İptal edilen (değerlendirme dışı) sorunun anahtar değeri; sunucu bu soruyu puanlamaz, puanını kalan sorulara dağıtır. */
const REMOVED = "-";

/**
 * Tek soru: şık düğmeleri (A–H'ye kadar) + iptal. İptal işaretlenince soru değerlendirme dışı kalır ("-");
 * iptal soruda şık seçilirse o şıklar doğru kabul edilir, "Herkese doğru" seçilirse herkes doğru sayılır ("*").
 */
function QuestionRow({ no, value, choices, cancelled, onCancel, onChange }: {
  no: number; value: string; choices: string[]; cancelled: boolean; onCancel: (on: boolean) => void; onChange: (v: string) => void;
}) {
  const all = value === "*";
  const removed = value === REMOVED;

  const click = (c: string) => {
    if (!cancelled) return onChange(value === c ? "" : c);
    const set = new Set(all || removed ? [] : value.split(""));
    if (set.has(c)) set.delete(c);
    else set.add(c);
    onChange(choices.filter((x) => set.has(x)).join("") || REMOVED);   // hiç şık kalmazsa yine değerlendirme dışı
  };

  return (
    <div className={`flex items-center gap-2 rounded-lg px-2 py-1 ${value === "" ? "bg-amber-50/70" : ""}`}>
      <span className="w-8 text-right text-sm font-semibold tabular-nums text-stone-400">{no}.</span>
      <div className="flex gap-1">
        {choices.map((c) => {
          const on = all || value.includes(c);
          return (
            <button key={c} type="button" onClick={() => click(c)} disabled={all}
              className={`h-8 w-8 rounded-full border text-sm font-semibold transition ${
                on ? "border-stone-900 bg-stone-900 text-white" : "border-stone-200 bg-white text-stone-500 hover:border-orange-400 hover:text-orange-600"
              } ${all ? "opacity-60" : ""}`}>
              {c}
            </button>
          );
        })}
      </div>
      <label className="ml-2 flex items-center gap-1 text-xs text-stone-500" title="İptal edilen soru değerlendirme dışı kalır; puanı kalan sorulara dağıtılır">
        <input type="checkbox" className="accent-orange-500" checked={cancelled} onChange={(e) => onCancel(e.target.checked)} /> İptal
      </label>
      {cancelled && (
        <label className="flex items-center gap-1 text-xs text-stone-500">
          <input type="checkbox" className="accent-orange-500" checked={all} onChange={(e) => onChange(e.target.checked ? "*" : REMOVED)} /> Herkese doğru
        </label>
      )}
      {removed && <span className="text-xs font-medium text-stone-400">değerlendirme dışı</span>}
    </div>
  );
}

/** Anahtarı tek satırda yazıp yapıştırmak için: "ABCDA EBC…" */
function QuickEntry({ answers, choices, onApply }: { answers: string[]; choices: string[]; onApply: (a: string[]) => void }) {
  const [text, setText] = useState(answers.map((a) => (a.length === 1 ? a : a === "" ? " " : "?")).join("").trimEnd());
  return (
    <div className="flex flex-wrap items-center gap-2">
      <label className="text-sm text-stone-500">Hızlı giriş:</label>
      <input className="input max-w-md font-mono uppercase tracking-widest" value={text} placeholder="ABCDAEBC…"
        onChange={(e) => setText(e.target.value.toUpperCase())} />
      <button className="btn-outline btn-sm" type="button"
        onClick={() => onApply(text.split("").map((c) => (choices.includes(c) ? c : "")))}>
        Uygula
      </button>
    </div>
  );
}

// ===================================================================== Açık uçlu

function OpenEndedQuestions({ exam, data, onDone, onBack }: StepProps & { data: AnswerKeyData }) {
  const qc = useQueryClient();
  const [d, setD, clearDraft] = useDraft(`${exam.id}:answer-key`, () => {
    const count = data.questionCount || 5;
    return {
      count,
      points: data.questionPoints.length ? data.questionPoints.map(String) : Array.from({ length: count }, () => "20"),
    };
  });

  useEffect(() => {
    setD((p) => (p.points.length === p.count ? p : { ...p, points: Array.from({ length: p.count }, (_, i) => p.points[i] ?? "") }));
  }, [d.count, setD]);

  const toast = useToast();
  const [aiApproved, setAiApproved] = useState(false); // [YZ]
  const nums = d.points.map(parseNum);
  const valid = nums.every((n) => n !== null && n > 0);
  const total = nums.reduce<number>((s, n) => s + (n ?? 0), 0);

  const save = useMutation({
    mutationFn: () => api.put(`/exams/${exam.id}/answer-key`, {
      totalPoints: total, questionCount: d.count, bookletCount: 1, keys: [], questionPoints: nums,
      ...(aiApproved ? { keySource: "ai", approved: true } : {}), // [YZ]
    }),
    onSuccess: async () => {
      clearDraft();
      qc.removeQueries({ queryKey: ["answer-key", exam.id] });
      qc.removeQueries({ queryKey: ["matching", exam.id] });
      qc.removeQueries({ queryKey: ["grades", exam.id] });
      await onDone();
    },
  });

  const distribute = () => setD((p) => ({ ...p, points: Array.from({ length: p.count }, () => String(Math.round((100 / p.count) * 100) / 100)) }));

  return (
    <div className="card p-6 sm:p-8">
      <StepHeader no={2} title="Sorular">Soru sayısını ve her sorunun kaç puan olduğunu girin.</StepHeader>
      {/* [YZ] */}
      <div className="mt-6 space-y-2">
        {data.aiSourced && !data.approvedAt && !aiApproved && (
          <Alert kind="warning">Bu sınavın soru puanları yapay zekâdan geldi ve henüz onaylanmadı. Onaylanana kadar 3. adıma geçilemez.</Alert>
        )}
        <AiKeyPanel examId={exam.id} fileCount={data.questionFiles?.length ?? 0} multipleChoice={false}
          onApprove={(res) => {
            const pts = res[0]?.points ?? [];
            if (pts.length > 0) setD({ count: pts.length, points: pts.map((x) => (x == null ? "" : String(x))) });
            setAiApproved(true);
            toast.info("YZ puanları forma aktarıldı. Boş puanları doldurup kaydedin.", 10000);
          }} />
      </div>
      <div className="mt-6 flex flex-wrap items-end gap-4">
        <div className="w-40">
          <label className="label">Soru sayısı</label>
          <input className="input" type="number" min={1} max={50} value={d.count}
            onChange={(e) => setD((p) => ({ ...p, count: Math.max(1, Math.min(50, Number(e.target.value) || 1)) }))} />
        </div>
        <button className="btn-outline" type="button" onClick={distribute}>100 puanı eşit dağıt</button>
        <div className={`text-sm ${Math.abs(total - 100) < 0.01 ? "text-emerald-700" : "text-amber-700"}`}>
          Toplam: <b>{fmt(total)}</b> puan
        </div>
      </div>
      <div className="mt-5 grid grid-cols-2 gap-3 sm:grid-cols-4 lg:grid-cols-6">
        {d.points.map((p, i) => (
          <div key={i}>
            <label className="label">{i + 1}. soru</label>
            <input className="input" inputMode="decimal" value={p}
              onChange={(e) => setD((x) => ({ ...x, points: x.points.map((y, j) => (j === i ? e.target.value : y)) }))} />
          </div>
        ))}
      </div>
      <div className="mt-4"><ErrorText error={save.error} /></div>
      <StepFooter onBack={onBack}>
        <button className="btn-primary" disabled={!valid || save.isPending} onClick={() => save.mutate()}>Kaydet ve İlerle →</button>
      </StepFooter>
    </div>
  );
}
