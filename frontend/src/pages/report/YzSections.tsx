// [YZ] Rapor sayfası: öğrenme çıktısı başarısı (nasıl hesaplandı ayrıntısıyla), iyileştirme önerileri ve öğretim elemanının değerlendirmesi.
import { useEffect, useLayoutEffect, useRef, useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { EvaluationFacts, EvaluationSections, ExamAnalysis, OutcomeStat, Report } from "../../api/types";
import { asPriority, priorityStyle, PRIORITY_TITLE } from "../../lib/outcomePriority";
import type { OutcomeContribution, Suggestion } from "../../api/yzTypes";
import { useConfirm, useToast } from "../../components/feedback";
import { ErrorDetails } from "../../components/ui";
import { AiDisclaimer, AI_DISABLED_TEXT } from "../../components/yz";
import { AiModelNote, AiWaiting } from "../../components/ai";

const BAR = "#60a5fa";
const LOW = "#dc2626";
const fmt = (n: number, d = 1) => n.toLocaleString("tr-TR", { maximumFractionDigits: d });

export function OutcomeSection({ r }: { r: Report }) {
  const [open, setOpen] = useState<string | null>(null);
  const threshold = r.outcomeThreshold ?? 60;
  if (r.outcomes.length === 0) return null;
  return (
    <section className="card p-5">
      <h2>Öğrenme çıktısı başarısı</h2>
      <p className="text-xs text-stone-500">
        Başarı = Σ(soru puanı × ağırlık × soru başarı oranı) / Σ(soru puanı × ağırlık). Ağırlık sorudaki öncelikten gelir
        (yalnız 1: 1,0 · 1+2: 0,6/0,4 · 1+3: 0,7/0,3 · 1+2+3: 0,5/0,3/0,2). Başarı hedefi %{fmt(threshold)} · hedefin altındakiler kırmızı
        {r.booklets.length > 1 && " · her kitapçık kendi eşleştirmesiyle hesaplanır"}
      </p>
      <div className="mt-4 space-y-3">
        {r.outcomes.map((o) => {
          const key = `${o.code}-${o.version ?? 1}`;
          const status = o.status ?? "Ok";
          const low = status !== "NotMeasured" && o.successRate < threshold;
          return (
            <div key={key}>
              <div className="grid grid-cols-[3.5rem_minmax(0,1fr)_auto] items-center gap-3">
                <span className="badge justify-center bg-orange-50 text-orange-700">{o.code}</span>
                <div>
                  <div className="text-sm text-stone-800">
                    {o.description}
                    {(o.version ?? 1) > 1 && <span className="ml-2 text-xs text-stone-400">v{o.version}{o.isActive === false && " · eski sürüm"}</span>}
                    {o.version === 1 && o.isActive === false && <span className="ml-2 text-xs text-stone-400">eski sürüm</span>}
                  </div>
                  <div className="mt-1.5 h-1.5 rounded-full bg-stone-100">
                    {status !== "NotMeasured" && <div className="h-1.5 rounded-full" style={{ width: `${Math.min(100, o.successRate)}%`, background: low ? LOW : BAR }} />}
                  </div>
                  <div className="mt-1 flex flex-wrap gap-x-4 text-xs text-stone-500">
                    <span>Ölçen soru: <b className="tabular-nums">{o.measuringQuestions ?? o.questions.length}</b></span>
                    <span>Toplam puan: <b className="tabular-nums">{fmt(o.totalPoints ?? 0, 2)}</b></span>
                    <span>İlişkili öğrenci: <b className="tabular-nums">{o.relatedStudents ?? 0}</b></span>
                    <span className="inline-flex flex-wrap items-center gap-1 text-stone-400">
                      Sorular:{" "}
                      {r.booklets.length > 1 && o.bookletQuestions && Object.keys(o.bookletQuestions).length > 0
                        ? Object.entries(o.bookletQuestions).sort().map(([b, qs]) => (
                          <span key={b} className="inline-flex flex-wrap items-center gap-1">
                            <span className="text-stone-500">{b}:</span><QuestionChips qs={qs} pri={o.bookletPriorities?.[b]} />
                          </span>))
                        : o.questions.length ? <QuestionChips qs={o.questions} pri={mainPriorities(o)} /> : "—"}
                    </span>
                    {(o.details?.length ?? 0) > 0 && (
                      <button className="no-print text-orange-700 hover:underline" onClick={() => setOpen(open === key ? null : key)}>
                        {open === key ? "Hesabı gizle" : "Nasıl hesaplandı?"}
                      </button>
                    )}
                  </div>
                </div>
                <div className="text-right">
                  {status === "NotMeasured" ? <span className="badge bg-stone-100 text-stone-600">Ölçülmedi</span> : (
                    <>
                      <span className={`text-sm font-semibold tabular-nums ${low ? "text-red-600" : "text-stone-900"}`}>%{fmt(o.successRate, 1)}</span>
                      {status === "InsufficientData" && <div className="text-[11px] text-amber-700">Yetersiz veri</div>}
                    </>
                  )}
                </div>
              </div>
              {open === key && o.details && <Breakdown rows={o.details} multi={r.booklets.length > 1} rate={o.successRate} />}
            </div>
          );
        })}
      </div>
    </section>
  );
}

/** [YZ] Çıktının ana soru listesine (ilk kitapçık) karşılık gelen öncelikler. */
function mainPriorities(o: OutcomeStat): number[] | undefined {
  if (!o.bookletPriorities || !o.bookletQuestions) return undefined;
  const k = Object.keys(o.bookletQuestions).find((b) => o.bookletQuestions![b].join(",") === o.questions.join(","));
  return k ? o.bookletPriorities[k] : undefined;
}

/** [YZ] Öncelik rozetli soru numaraları (renk: 1 turuncu, 2 mavi, 3 yeşil). */
function QuestionChips({ qs, pri }: { qs: number[]; pri?: number[] | null }) {
  return (
    <>
      {qs.map((q, i) => pri?.[i] ? (
        <span key={q} title={PRIORITY_TITLE[asPriority(pri[i])]} style={priorityStyle(pri[i])}
          className="inline-flex min-w-[1.5rem] justify-center rounded border px-1 text-[11px] font-medium tabular-nums">{q}</span>
      ) : <span key={q} className="tabular-nums">{q}{i < qs.length - 1 ? "," : ""}</span>)}
    </>
  );
}

function Breakdown({ rows, multi, rate }: { rows: OutcomeContribution[]; multi: boolean; rate: number }) {
  const sumW = rows.reduce((a, x) => a + x.weightedPoints, 0);
  const sumC = rows.reduce((a, x) => a + x.contribution, 0);
  return (
    <div className="no-print ml-[4.25rem] mt-2 overflow-x-auto rounded-lg border border-stone-200 bg-stone-50/60 p-3">
      <table className="w-full text-xs">
        <thead>
          <tr className="text-left text-stone-500">
            {multi && <th className="py-1 pr-3 font-medium">Kitapçık</th>}
            <th className="py-1 pr-3 font-medium">Soru</th><th className="py-1 pr-3 font-medium">Öncelik</th>
            <th className="py-1 pr-3 text-right font-medium">Soru puanı</th><th className="py-1 pr-3 text-right font-medium">Ağırlık</th>
            <th className="py-1 pr-3 text-right font-medium">Soru başarı oranı</th><th className="py-1 text-right font-medium">Katkı (puan)</th>
          </tr>
        </thead>
        <tbody className="tabular-nums text-stone-800">
          {rows.map((x, i) => (
            <tr key={i} className="border-t border-stone-200">
              {multi && <td className="py-1 pr-3">{x.booklet}</td>}
              <td className="py-1 pr-3">S{x.questionNo}</td>
              <td className="py-1 pr-3">
                {(() => { const p = asPriority(x.priority ?? (x.relation === 0 ? 1 : 3)); return (
                  <span title={PRIORITY_TITLE[p]} style={priorityStyle(p)} className="inline-flex rounded border px-1.5 text-[11px] font-semibold">{p}. öncelik</span>); })()}
              </td>
              <td className="py-1 pr-3 text-right">{fmt(x.questionPoints, 2)}</td>
              <td className="py-1 pr-3 text-right">{fmt(x.weight, 2)}</td>
              <td className="py-1 pr-3 text-right">%{fmt(x.rate, 1)}</td>
              <td className="py-1 text-right">{fmt(x.contribution, 2)} / {fmt(x.weightedPoints, 2)}</td>
            </tr>
          ))}
        </tbody>
        <tfoot>
          <tr className="border-t border-stone-300 font-semibold">
            <td className="py-1" colSpan={multi ? 6 : 5}>Toplam{multi && " (kitapçıklar öğrenci sayısıyla ağırlıklandırılır)"}</td>
            <td className="py-1 text-right">{fmt(sumC, 2)} / {fmt(sumW, 2)} → %{fmt(rate, 1)}</td>
          </tr>
        </tfoot>
      </table>
    </div>
  );
}

// ------------------------------------------------------------------ iyileştirme önerileri

const KIND: Record<string, string> = { konu_tekrari: "Konu tekrarı", ornek_soru: "Örnek soru", soru_ifadesi: "Soru ifadesi", diger: "Diğer" };

export function SuggestionsSection({ r, examId }: { r: Report; examId: number }) {
  const list = r.suggestions ?? [];
  const canWrite = r.canWrite ?? true; // [RAPOR2] salt-okuma: karar/düzenleme düğmeleri gizlenir
  return (
    <section className="card space-y-4 p-5 print:p-3">
      <div>
        <h2>İyileştirme önerileri</h2>
        <p className="text-xs text-stone-500 print:hidden">
          Öneriler gerçek istatistikle doğrulanır{canWrite ? "; kabul edebilir, düzenleyebilir ya da reddedebilirsiniz" : ""}. Kabul/düzenlenenler Excel raporuna yazılır.
        </p>
      </div>
      {list.length === 0 ? (
        <p className="no-print text-sm text-stone-500">Henüz öneri yok.{canWrite && <> "Genel değerlendirme"yi oluşturduğunuzda öneriler burada görünür.</>}</p>
      ) : (
        <div className="grid gap-3 md:grid-cols-2">{list.map((s) => <SuggestionCard key={s.id} s={s} examId={examId} canWrite={canWrite} />)}</div>
      )}
      {list.length > 0 && <AiDisclaimer />}
      <EvaluationBox examId={examId} initial={r.instructorEvaluation ?? ""} canWrite={canWrite} />
    </section>
  );
}

function SuggestionCard({ s, examId, canWrite }: { s: Suggestion; examId: number; canWrite: boolean }) {
  const qc = useQueryClient();
  const [editing, setEditing] = useState(false);
  const [text, setText] = useState(s.instructorText ?? s.text);
  const decide = useMutation({
    mutationFn: (v: { status: number; text?: string }) => api.put(`/exams/${examId}/suggestions/${s.id}`, { status: v.status, instructorText: v.text ?? null }),
    onSuccess: () => { setEditing(false); qc.invalidateQueries({ queryKey: ["report", String(examId)] }); },
  });
  const tone = s.status === 1 || s.status === 2 ? "border-emerald-200 bg-emerald-50/40" : s.status === 3 ? "border-stone-200 bg-stone-50 opacity-70" : "border-stone-200 bg-white";
  return (
    <div className={`rounded-xl border p-4 ${tone}`}>
      <div className="flex items-center justify-between gap-2">
        <span className="badge bg-orange-50 text-orange-700">{KIND[s.kind] ?? s.kind}</span>
        <span className="text-[11px] text-stone-400">{["Öneri", "Kabul edildi", "Düzenlendi", "Reddedildi"][s.status]}</span>
      </div>
      {editing ? (
        <textarea className="input mt-2 min-h-[4.5rem]" value={text} onChange={(e) => setText(e.target.value)} />
      ) : (
        <p className={`mt-2 text-sm leading-relaxed text-stone-800 ${s.status === 3 ? "line-through" : ""}`}>{s.status === 2 && s.instructorText ? s.instructorText : s.text}</p>
      )}
      <p className="mt-2 text-xs text-stone-500">{s.evidence}{s.note && <span className="ml-1 text-amber-700">· {s.note}</span>}</p>
      {decide.error && <div className="mt-2"><ErrorDetails error={decide.error} /></div>}
      {canWrite && <div className="no-print mt-3 flex flex-wrap gap-2">
        {editing ? (
          <>
            <button className="btn-primary btn-sm" disabled={decide.isPending || !text.trim()} onClick={() => decide.mutate({ status: 2, text })}>Kaydet</button>
            <button className="btn-outline btn-sm" onClick={() => setEditing(false)}>Vazgeç</button>
          </>
        ) : (
          <>
            <button className="btn-outline btn-sm" disabled={decide.isPending || s.status === 1} onClick={() => decide.mutate({ status: 1 })}>Kabul et</button>
            <button className="btn-outline btn-sm" disabled={decide.isPending} onClick={() => setEditing(true)}>Düzenle</button>
            <button className="btn-outline btn-sm text-red-600" disabled={decide.isPending || s.status === 3} onClick={() => decide.mutate({ status: 3 })}>Reddet</button>
            {s.status !== 0 && <button className="btn-outline btn-sm" disabled={decide.isPending} onClick={() => decide.mutate({ status: 0 })}>Geri al</button>}
          </>
        )}
      </div>}
    </div>
  );
}

function EvaluationBox({ examId, initial, canWrite }: { examId: number; initial: string; canWrite: boolean }) {
  const toast = useToast();
  const qc = useQueryClient();
  const [text, setText] = useState(initial);
  useEffect(() => setText(initial), [initial]);
  const save = useMutation({
    mutationFn: () => api.put(`/exams/${examId}/evaluation`, { text }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ["report", String(examId)] }); toast.success("Değerlendirmeniz kaydedildi."); },
  });
  if (!canWrite) {
    // [RAPOR2] salt-okuma: yalnızca öğretim elemanının yazdığı değerlendirme gösterilir
    return initial ? (
      <div>
        <div className="label">Öğretim elemanının değerlendirmesi</div>
        <p className="whitespace-pre-wrap text-sm text-stone-800">{initial}</p>
      </div>
    ) : null;
  }
  return (
    <div>
      <label className="label" htmlFor="kendi-degerlendirme">Kendi değerlendirmem</label>
      <textarea id="kendi-degerlendirme" className="input min-h-[5rem] print:hidden" maxLength={4000} value={text} onChange={(e) => setText(e.target.value)}
        placeholder="Sınav sonuçlarına ilişkin kendi değerlendirmenizi yazın (Excel raporuna da eklenir)." />
      {initial && <p className="hidden whitespace-pre-wrap text-[10px] print:block">{initial}</p>}
      {save.error && <ErrorDetails error={save.error} />}
      <div className="no-print mt-2 flex justify-end">
        <button className="btn-outline btn-sm" disabled={save.isPending || text === initial} onClick={() => save.mutate()}>Kaydet</button>
      </div>
    </div>
  );
}

// ------------------------------------------------------------------ genel değerlendirme

// [YZ] Tasarım A (13.12.2026): sayılar karta sistemce yazılır, metin yalnızca yorum ve iyileştirmedir.
const EVAL_FIELDS: { key: keyof EvaluationSections; title: string; hint: string }[] = [
  { key: "genelBasari", title: "Yorum", hint: "Sonuçların ne anlama geldiği: başarı düzeyi, zorlanılan konular, çeldiriciler (2-3 cümle)." },
  { key: "iyilestirmeOnerileri", title: "İyileştirme", hint: "Zorlanılan konuların derste nasıl ele alınacağı (1-2 cümle)." },
];

const qList = (nos: number[]) => nos.map((n) => `S${n}`).join(", ");

/** Kartın sistemce hesaplanan kısmı: özet etiketleri, öğrenme çıktıları, en zor sorular. */
function FactsBlock({ f }: { f: EvaluationFacts }) {
  const chip = "inline-flex items-center rounded-md px-2 py-0.5 text-xs tabular-nums";
  const reachedLow = f.outcomesMeasured > 0 && f.outcomesReached < f.outcomesMeasured;
  return (
    <div className="mt-3 space-y-4 print:space-y-2">
      <div className="flex flex-wrap gap-1.5">
        <span className={`${chip} bg-stone-100 text-stone-700`}>Ortalama {fmt(f.mean, 2)}</span>
        <span className={`${chip} bg-stone-100 text-stone-700`}>Medyan {fmt(f.median, 2)}</span>
        {f.passRate !== null && <span className={`${chip} bg-stone-100 text-stone-700`}>Geçme %{fmt(f.passRate, 1)}</span>}
        {f.outcomesMeasured > 0 && (
          <span className={`${chip} ${reachedLow ? "bg-red-50 text-red-700" : "bg-emerald-50 text-emerald-700"}`}>
            Hedefe ulaşan çıktı {f.outcomesReached}/{f.outcomesMeasured}
          </span>
        )}
      </div>
      {f.outcomes.length > 0 && (
        <div>
          <div className="text-xs font-medium text-stone-500">Öğrenme çıktıları (hedef %{fmt(f.threshold, 0)})</div>
          <div className="mt-1.5 grid gap-x-6 gap-y-1.5 md:grid-cols-2 print:grid-cols-2">
            {f.outcomes.map((o) => (
              <div key={o.code} className="grid grid-cols-[4.5rem_minmax(0,1fr)_3.5rem] items-center gap-2 text-sm" title={o.description}>
                <span className="truncate text-xs font-medium text-stone-700">{o.code}</span>
                <div className="h-1.5 rounded-full bg-stone-100">
                  {o.rate !== null && <div className="h-1.5 rounded-full" style={{ width: `${Math.min(100, o.rate)}%`, background: o.below ? LOW : BAR }} />}
                </div>
                <span className={`text-right text-xs tabular-nums ${o.below ? "font-semibold text-red-600" : "text-stone-700"}`}>
                  {o.rate === null ? "ölçülmedi" : `%${fmt(o.rate, 1)}`}
                </span>
              </div>
            ))}
          </div>
        </div>
      )}
      {f.hardest.length > 0 && (
        <div>
          <div className="text-xs font-medium text-stone-500">En zor sorular</div>
          <div className="mt-1.5 flex flex-wrap gap-1.5">
            {f.hardest.map((q) => <span key={q.no} className={`${chip} bg-orange-50 text-orange-800`}>S{q.no} · %{fmt(q.rate, 1)}</span>)}
          </div>
          {f.distractors.length > 0 && (
            <p className="mt-1.5 text-xs text-stone-500">Yanlış şıkkın doğru şıktan çok seçildiği sorular: {qList(f.distractors)}</p>
          )}
        </div>
      )}
    </div>
  );
}
const EMPTY_SECTIONS: EvaluationSections = { genelBasari: "", zorlanilanKonular: "", basariliCiktilar: "", eksikKazanimlar: "", iyilestirmeOnerileri: "" };
const EVAL_MAX = 2000;

/** İçeriğine göre otomatik büyüyen metin kutusu. */
function AutoTextarea({ value, onChange, id, placeholder }: { value: string; onChange: (v: string) => void; id: string; placeholder?: string }) {
  const ref = useRef<HTMLTextAreaElement>(null);
  useLayoutEffect(() => {
    const el = ref.current;
    if (!el) return;
    el.style.height = "auto";
    el.style.height = `${el.scrollHeight + 2}px`;
  }, [value]);
  return <textarea ref={ref} id={id} rows={2} className="input min-h-[3.5rem] resize-none overflow-hidden" maxLength={EVAL_MAX} value={value} placeholder={placeholder} onChange={(e) => onChange(e.target.value)} />;
}

/** Sınavın tamamını kapsayan "Genel değerlendirme": yapay zekâ ile oluşturulur, öğretim elemanı düzenler ya da tamamen kendisi yazar. */
export function EvaluationSection({ examId, facts, analysis, canAnalyze, aiEnabled, canWrite }: { examId: number; facts: EvaluationFacts | null; analysis: ExamAnalysis | null; canAnalyze: boolean; aiEnabled: boolean; canWrite: boolean }) {
  const qc = useQueryClient();
  const toast = useToast();
  const confirm = useConfirm();
  const [editing, setEditing] = useState(false);
  const [manual, setManual] = useState(false);
  const [draft, setDraft] = useState<EvaluationSections>(EMPTY_SECTIONS);
  const [lastNotes, setLastNotes] = useState<string[]>([]);
  const refresh = () => qc.invalidateQueries({ queryKey: ["report", String(examId)] });

  const sections: EvaluationSections = analysis?.sections ?? { ...EMPTY_SECTIONS, genelBasari: analysis?.summary ?? "", iyilestirmeOnerileri: analysis?.action ?? "" };
  const source = analysis?.source ?? (analysis?.edited ? "ai_edited" : "ai");
  const visible = EVAL_FIELDS.filter((f) => sections[f.key].trim());

  const generate = useMutation({
    mutationFn: () => api.post<ExamAnalysis>(`/exams/${examId}/report/analysis`),
    onSuccess: async (r) => {
      setEditing(false);
      setLastNotes(r.notes ?? []);
      await refresh();
      toast.success(r.model ? `Genel değerlendirme oluşturuldu (${r.model}).` : "Genel değerlendirme oluşturuldu.");
    },
  });
  const save = useMutation({
    mutationFn: () => api.put<ExamAnalysis>(`/exams/${examId}/report/analysis`, { genelBasari: draft.genelBasari, iyilestirmeOnerileri: draft.iyilestirmeOnerileri, manual }),
    onSuccess: async () => {
      setEditing(false);
      await refresh();
      toast.success("Genel değerlendirme kaydedildi.");
    },
  });
  const startEdit = (asManual: boolean) => {
    setDraft(asManual ? EMPTY_SECTIONS : sections);
    setManual(asManual);
    setEditing(true);
  };
  const regenerate = async () => {
    if (analysis && !(await confirm({ title: "Yeniden oluşturulsun mu?", message: "Mevcut değerlendirme ve yaptığınız düzenlemeler silinir; yerine yeni bir yapay zekâ değerlendirmesi yazılır.", confirmText: "Yeniden oluştur" }))) return;
    generate.mutate();
  };
  const busy = generate.isPending || save.isPending;
  const sparkle = (
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-3.5 w-3.5 text-orange-500" aria-hidden>
      <path d="M12 3l1.8 4.7L18.5 9.5l-4.7 1.8L12 16l-1.8-4.7L5.5 9.5l4.7-1.8L12 3zM19 15l.8 2.2L22 18l-2.2.8L19 21l-.8-2.2L16 18l2.2-.8L19 15z" />
    </svg>
  );
  const badge = source === "manual" ? "Öğretim elemanının değerlendirmesi"
    : source === "ai_edited" ? "Yapay zekâ ile oluşturuldu, düzenlendi"
    : analysis?.model ? `Yapay zekâ ile oluşturuldu (${analysis.model})` : "Yapay zekâ ile oluşturuldu";
  const aiBtnTitle = !aiEnabled ? AI_DISABLED_TEXT : canAnalyze ? undefined : "Sınava giren öğrenci yok";

  return (
    <section className={`card p-5 print:p-3 ${analysis || facts ? "" : "no-print"}`}>
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2>Genel değerlendirme</h2>
          <p className="text-xs text-stone-500 print:hidden">
            {analysis
              ? <>{badge} · {new Date(analysis.generatedAt).toLocaleString("tr-TR", { dateStyle: "short", timeStyle: "short" })} · Excel raporuna da yazılır</>
              : "Sayılar sınav sonuçlarından hesaplanır; yorum ve iyileştirme metnini yapay zekâ ile oluşturabilir ya da kendiniz yazabilirsiniz."}
          </p>
          {analysis && <p className="hidden text-[10px] text-stone-500 print:block">{badge}</p>}
        </div>
        {!editing && canWrite && (
          <div className="no-print flex gap-2">
            {analysis ? (
              <>
                <button className="btn-outline btn-sm" disabled={busy} onClick={() => startEdit(false)}>Düzenle</button>
                {aiEnabled && (
                  <button className="btn-outline btn-sm gap-1.5" disabled={busy || !canAnalyze} onClick={regenerate} title={aiBtnTitle}>
                    {sparkle}{generate.isPending ? "Analiz ediliyor…" : "Yeniden oluştur"}
                  </button>
                )}
              </>
            ) : (
              <>
                <button className="btn-outline btn-sm" disabled={busy} onClick={() => startEdit(true)}>Kendim yazacağım</button>
                {aiEnabled && (
                  <button className="btn-outline btn-sm gap-1.5" disabled={busy || !canAnalyze} onClick={() => generate.mutate()} title={aiBtnTitle}>
                    {sparkle}{generate.isPending ? "Analiz ediliyor…" : "Yapay zekâ ile oluştur"}
                  </button>
                )}
              </>
            )}
          </div>
        )}
      </div>

      {analysis?.stale && !editing && (
        <p className="no-print mt-2 rounded-lg bg-amber-50 px-3 py-2 text-xs text-amber-900">
          Bu değerlendirmeden sonra sınav verisi değişti.{canWrite && aiEnabled && source !== "manual" && <> Güncel sonuçlara göre yorum için "Yeniden oluştur"u kullanın.</>}
        </p>
      )}

      {generate.isPending && <div className="no-print mt-3"><AiWaiting active>Gemini sınav sonuçlarını yorumluyor…</AiWaiting></div>}
      {!generate.isPending && lastNotes.length > 0 && analysis?.model && (
        <div className="no-print mt-3"><AiModelNote what="Bu değerlendirmede" model={analysis.model} notes={lastNotes} /></div>
      )}
      {generate.error && <div className="mt-3"><ErrorDetails error={generate.error} /></div>}

      {facts && <FactsBlock f={facts} />}

      {editing ? (
        <div className="mt-3 space-y-3">
          {EVAL_FIELDS.map((f) => (
            <label key={f.key} className="block" htmlFor={`ev-${f.key}`}>
              <span className="label">{f.title}</span>
              <AutoTextarea id={`ev-${f.key}`} value={draft[f.key]} placeholder={f.hint} onChange={(v) => setDraft((d) => ({ ...d, [f.key]: v }))} />
            </label>
          ))}
          {save.error && <ErrorDetails error={save.error} />}
          <div className="flex justify-end gap-2">
            <button className="btn-outline btn-sm" disabled={busy} onClick={() => setEditing(false)}>Vazgeç</button>
            <button className="btn-primary btn-sm" disabled={busy || EVAL_FIELDS.every((f) => !draft[f.key].trim())} onClick={() => save.mutate()}>Kaydet</button>
          </div>
        </div>
      ) : analysis ? (
        <div className="mt-4 space-y-3 border-t border-stone-100 pt-3 print:space-y-1">
          {visible.map((f) => (
            <div key={f.key}>
              <div className="text-xs font-medium text-stone-500">{f.title}</div>
              <p className="mt-0.5 whitespace-pre-wrap text-sm leading-relaxed text-stone-800 print:text-[10px]">{sections[f.key]}</p>
            </div>
          ))}
        </div>
      ) : (
        !generate.isPending && !generate.error && (
          <p className="no-print mt-4 border-t border-stone-100 pt-3 text-sm text-stone-500">
            Henüz yorum yazılmadı.{canWrite && (aiEnabled ? <> <b>Yapay zekâ ile oluştur</b> ile tek tıkla hazırlayın ya da <b>Kendim yazacağım</b> ile kendiniz yazın.</> : <> <b>Kendim yazacağım</b> ile kendiniz yazın.</>)}
          </p>
        )
      )}
      {facts && facts.unmapped.length > 0 && (
        <p className="mt-3 rounded-lg bg-amber-50 px-3 py-2 text-xs text-amber-900">
          {qList(facts.unmapped)} hiçbir öğrenme çıktısıyla eşleştirilmemiş; bu sorular çıktı başarısına katılmıyor.
          {canWrite && <> Sınav girişinin 5. adımında eşleştirebilirsiniz.</>}
        </p>
      )}
      {analysis && source !== "manual" && <AiDisclaimer className="mt-2" />}
      {!aiEnabled && canWrite && <p className="no-print mt-2 text-xs text-stone-500">{AI_DISABLED_TEXT}</p>}
    </section>
  );
}
