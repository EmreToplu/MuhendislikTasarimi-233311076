import { useEffect, useMemo, useRef, useState } from "react";
import { usePageTour } from "../components/Tour";
import { Link, useParams } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Bar, BarChart, CartesianGrid, Cell, ResponsiveContainer, Tooltip as ReTooltip, XAxis, YAxis } from "recharts";
import { api } from "../api/client";
import { OutcomeSection, SuggestionsSection } from "./report/YzSections";
import { AiDisclaimer, AI_DISABLED_TEXT } from "../components/yz";
import type { ExamAnalysis, QuestionStat, Report, ReportStudent } from "../api/types";
import { useToast } from "../components/feedback";
import { Alert, ErrorDetails, ErrorText, Logo, Spinner, StatTile } from "../components/ui";
import { GradeHistoryModal, HistoryButton } from "../components/GradeHistory"; // [SINAV]
import { AiModelNote, AiWaiting } from "../components/ai";
import { examHeading, fmt, methodLabel } from "../lib/labels";
import { ClassSummaryTiles, DownloadMenu, ExemplarCard, ItemAnalysisCard, LetterDistribution, StudentOutcomeLine } from "./report/ReportExtras"; // [RAPOR]

const BAR = "#60a5fa";   // normal (gök mavisi)
const LOW = "#dc2626";   // zor soru (doğru oranı %40 altı)
const GRID = "#f1f0ef";
const VOID = "#a8a29e";   // iptal edilen soru (herkese doğru)
/** Anahtarı "*" olan, herkese doğru sayılan iptal soru. */
// "Tümü": herkese doğru; "İptal": değerlendirme dışı (puanı kalan sorulara dağıtıldı)
const isVoided = (q: QuestionStat) => q.correctAnswer === "Tümü" || q.correctAnswer === "İptal";
/** Birden fazla şıkkın doğru kabul edildiği iptal soru (ör. "AC"). */
const isMultiKey = (q: QuestionStat) => q.correctAnswer.length > 1 && !isVoided(q);

/** Sınav sonuç raporu */
export default function ReportPage() {
  usePageTour("rapor");
  const { examId } = useParams();
  const report = useQuery({ queryKey: ["report", examId], queryFn: () => api.get<Report>(`/exams/${examId}/report`), staleTime: 0 });
  const [booklet, setBooklet] = useState<string | null>(null);
  const [compare, setCompare] = useState<string[]>([]);
  const [historyOf, setHistoryOf] = useState<{ studentNo: string; fullName: string } | null>(null); // [SINAV]

  const r = report.data;
  // Çok kitapçıkta "Tümü" (A sırasıyla tüm öğrenciler) en solda ve varsayılan seçim
  const sets = useMemo(() => (r ? (r.allBooklets ? [r.allBooklets, ...r.booklets] : r.booklets) : []), [r]);
  const bk = useMemo(() => sets.find((b) => b.booklet === booklet) ?? sets[0], [sets, booklet]);
  const isAll = !!r?.allBooklets && bk === r.allBooklets;
  const missing = useMemo(() => new Set(isAll ? r?.allMissing ?? [] : []), [isAll, r]);

  if (report.isLoading) return <Spinner />;
  if (report.error) return <ErrorText error={report.error} />;
  const e = r!.exam;
  const isMc = e.method !== "OpenEnded"; // [SINAV] karma de optik (ÇS) bölümü içerir
  const isMixed = e.method === "Mixed";
  const openQs = r!.openQuestions ?? [];
  const s = r!.summary;
  const total = s.count + r!.absentCount;

  return (
    <div className="space-y-6">
      <div className="no-print">
        <Link to={`/ders/${e.courseId}`} className="inline-flex items-center gap-1 text-sm text-stone-500 hover:text-stone-900">
          <span aria-hidden>←</span> {e.courseCode} · {e.courseName}
        </Link>
      </div>

      {/* Yazdırmada görünen başlık */}
      <div className="hidden items-center gap-3 print:flex">
        <Logo size={56} />
        <div>
          <div className="font-semibold">Selçuk Üniversitesi · Sınav Sonuç Raporu</div>
          <div className="text-sm">{e.courseCode} {e.courseName} · {e.academicYear}</div>
        </div>
      </div>

      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1>{examHeading(e)} Sonuç Raporu</h1>
          <p className="mt-1 text-sm text-stone-500">{e.courseCode} · {e.courseName} · {e.academicYear} · {methodLabel[e.method]} · {e.questionCount} soru</p>
        </div>
        <div data-tour="rapor-islemler" className="no-print flex gap-2">
          <button className="btn-outline" onClick={() => window.print()}>
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4">
              <path d="M7 9V3h10v6M7 18H5a2 2 0 0 1-2-2v-5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v5a2 2 0 0 1-2 2h-2M7 14h10v7H7z" />
            </svg>
            Yazdır
          </button>
          <DownloadMenu r={r!} />
        </div>
      </div>

      {/* Özet */}
      <div data-tour="rapor-kutular" className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-5 print:grid-cols-5 print:gap-2">
        <StatTile label="Sınava katılan" value={s.count} sub={`/${total}`} />
        <StatTile label="Ortalama" value={fmt(s.mean)} />
        <StatTile label="Medyan" value={fmt(s.median)} />
        <StatTile label="Std. sapma" value={fmt(s.stdDev)} />
        <StatTile label="Min / Max" value={<>{fmt(s.min)}<span className="mx-1 text-stone-300">/</span>{fmt(s.max)}</>} />
      </div>

      {(r!.pointWarnings ?? []).map((w, i) => <Alert key={i} kind="warning">{w}</Alert>)}
      {/* [RAPOR] katılım, geçme oranı, geçme eşiği */}
      {r!.class && <ClassSummaryTiles c={r!.class} />}

      {/* Yapay zekâ ile kısa sınav analizi */}
      <div data-tour="rapor-analiz"><AnalysisCard examId={e.id} analysis={r!.analysis ?? null} canAnalyze={s.count > 0} aiEnabled={r!.aiEnabled ?? true} canWrite={r!.canWrite ?? true} /></div>

      {/* [RAPOR] harf notu ve başarı dağılımı */}
      {r!.class && <LetterDistribution c={r!.class} />}

      {/* Grafikler yan yana */}
      <div data-tour="rapor-grafik" className="grid items-start gap-4 lg:grid-cols-[minmax(0,1.2fr)_minmax(0,1.8fr)]">
        <section className="card p-5">
          <h2>Puan dağılımı</h2>
          <p className="text-xs text-stone-500">Öğrencilerin hangi puan aralığında yığıldığı</p>
          <div className="mt-3 h-52">
            <ResponsiveContainer width="100%" height="100%">
              <BarChart data={r!.histogram} margin={{ top: 16, right: 4, left: -24, bottom: 0 }}>
                <CartesianGrid vertical={false} stroke={GRID} />
                <XAxis dataKey="label" tick={{ fontSize: 11, fill: "#78716c" }} axisLine={{ stroke: "#e7e5e4" }} tickLine={false} interval={0} />
                <YAxis allowDecimals={false} tick={{ fontSize: 11, fill: "#a8a29e" }} axisLine={false} tickLine={false} />
                <ReTooltip cursor={{ fill: "rgba(96,165,250,0.12)" }} contentStyle={{ borderRadius: 8, border: "1px solid #e7e5e4", fontSize: 12 }} itemStyle={{ color: "#57534e" }} formatter={(v: number) => [`${v} öğrenci`, "Sayı"]} labelFormatter={(l) => `Puan ${l}`} />
                <Bar dataKey="count" fill={BAR} radius={[4, 4, 0, 0]} maxBarSize={36} isAnimationActive={false}
                  label={{ position: "top", fontSize: 10, fill: "#78716c", formatter: (v: number) => (v ? v : "") }} />
              </BarChart>
            </ResponsiveContainer>
          </div>
        </section>

        {bk && (
          <section className="card p-5">
            <div className="flex items-start justify-between gap-3">
              <div>
                <h2>Soru bazlı başarı analizi</h2>
                <p className="text-xs text-stone-500">
                  {isMc ? "Her sorunun doğru cevaplanma oranı" : "Sorudan alınan ortalama puanın soru puanına oranı"}
                  {" · "}<span style={{ color: LOW }}>■</span> %40'ın altı
                  {isMc && bk.questions.some(isVoided) && <>{" · "}<span style={{ color: VOID }}>■</span> iptal / herkese doğru</>}
                  {isAll && <> · tüm öğrenciler, soru numaraları {r!.booklets[0].booklet} kitapçığına göre</>}
                </p>
                {isAll && (r!.allNotes ?? []).map((n, i) => <p key={i} className="mt-1 text-xs text-amber-700">{n}</p>)}
              </div>
              {sets.length > 1 && <BookletSwitch booklets={sets.map((b) => b.booklet)} value={bk.booklet} onChange={setBooklet} />}
            </div>
            <QuestionChart questions={bk.questions} mc={isMc} missing={missing} resetKey={bk.booklet} />
          </section>
        )}
      </div>

      {/* [SINAV] Karma sınavın açık uçlu soruları: ortalama puan / soru puanı */}
      {isMixed && openQs.length > 0 && (
        <section className="card p-5">
          <h2>Açık uçlu soru analizi</h2>
          <p className="text-xs text-stone-500">Sorudan alınan ortalama puanın soru puanına oranı · <span style={{ color: LOW }}>■</span> %40'ın altı</p>
          <QuestionChart questions={openQs} mc={false} missing={new Set()} resetKey="open" />
        </section>
      )}

      {/* Şık dağılımı: kayan kartlar */}
      {isMc && bk && <ChoiceCarousel questions={missing.size ? bk.questions.filter((q) => !missing.has(q.questionNo)) : bk.questions} booklet={r!.booklets.length > 1 ? (isAll ? `Tümü (${r!.booklets[0].booklet} sırasıyla)` : `${bk.booklet} kitapçığı`) : null} choices={(r!.choiceLetters || "ABCDE").split("")} />}

      {/* [RAPOR] madde analizi (seçili kitapçık / Tümü) */}
      {bk && <ItemAnalysisCard set={bk} mc={isMc} isAll={isAll} missing={missing}
        label={r!.booklets.length > 1 ? (isAll ? `Tümü (${r!.booklets[0].booklet} sırasıyla)` : `${bk.booklet} kitapçığı`) : null} />}

      {/* [YZ] Öğrenme çıktıları (ağırlıklı başarı, eşik, nasıl hesaplandı) ve iyileştirme önerileri */}
      <OutcomeSection r={r!} />
      <SuggestionsSection r={r!} examId={e.id} />

      <ExemplarCard r={r!} onInspect={(no) => setCompare((c) => (c.includes(no) || c.length >= 5 ? c : [...c, no]))} />

      <StudentCompare students={r!.students} selected={compare} onChange={setCompare} mc={isMc} onHistory={setHistoryOf} />
      <GradeHistoryModal examId={e.id} student={historyOf} onClose={() => setHistoryOf(null)} />
    </div>
  );
}

// ------------------------------------------------------------------ sınav analizi

function AnalysisCard({ examId, analysis, canAnalyze, aiEnabled, canWrite }: { examId: number; analysis: ExamAnalysis | null; canAnalyze: boolean; aiEnabled: boolean; canWrite: boolean }) {
  const qc = useQueryClient();
  const toast = useToast();
  const [editing, setEditing] = useState(false);
  const [summary, setSummary] = useState("");
  const [action, setAction] = useState("");
  const refresh = () => qc.invalidateQueries({ queryKey: ["report", String(examId)] });

  const [lastNotes, setLastNotes] = useState<string[]>([]);
  const generate = useMutation({
    mutationFn: () => api.post<ExamAnalysis>(`/exams/${examId}/report/analysis`),
    onSuccess: async (r) => {
      setEditing(false);
      setLastNotes(r.notes ?? []);
      await refresh();
      toast.success(r.model ? `Sınav analizi oluşturuldu (${r.model}).` : "Sınav analizi oluşturuldu.");
    },
  });
  const save = useMutation({
    mutationFn: () => api.put<ExamAnalysis>(`/exams/${examId}/report/analysis`, { summary, action }),
    onSuccess: async () => {
      setEditing(false);
      await refresh();
      toast.success("Analiz metni kaydedildi.");
    },
  });
  const startEdit = () => {
    setSummary(analysis?.summary ?? "");
    setAction(analysis?.action ?? "");
    setEditing(true);
  };
  const busy = generate.isPending || save.isPending;
  const sparkle = (
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-3.5 w-3.5 text-orange-500" aria-hidden>
      <path d="M12 3l1.8 4.7L18.5 9.5l-4.7 1.8L12 16l-1.8-4.7L5.5 9.5l4.7-1.8L12 3zM19 15l.8 2.2L22 18l-2.2.8L19 21l-.8-2.2L16 18l2.2-.8L19 15z" />
    </svg>
  );

  return (
    <section className={`card p-5 print:p-3 ${analysis ? "" : "no-print"}`}>
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2>Sınav analizi</h2>
          <p className="text-xs text-stone-500 print:hidden">
            {analysis
              ? <>{analysis.model ? `${analysis.model} ile oluşturuldu` : "Yapay zekâ ile oluşturuldu"}{analysis.edited && " · öğretim üyesi tarafından düzenlendi"} · {new Date(analysis.generatedAt).toLocaleString("tr-TR", { dateStyle: "short", timeStyle: "short" })} · Excel raporuna da yazılır</>
              : "Öğrencilerin genel performansı ve en düşük oranda cevaplanan sorulara göre kısa değerlendirme. Excel raporuna da yazılır."}
          </p>
        </div>
        {!editing && canWrite && (
          <div className="no-print flex gap-2">
            {analysis && <button className="btn-outline btn-sm" disabled={busy} onClick={startEdit}>Düzenle</button>}
            <button className="btn-outline btn-sm gap-1.5" disabled={busy || !canAnalyze || !aiEnabled} onClick={() => generate.mutate()}
              title={!aiEnabled ? AI_DISABLED_TEXT : canAnalyze ? undefined : "Sınava giren öğrenci yok"}>
              {sparkle}
              {generate.isPending ? "Analiz ediliyor…" : analysis ? "Yeniden oluştur" : "Analiz oluştur"}
            </button>
          </div>
        )}
      </div>

      {analysis?.stale && !editing && (
        <p className="no-print mt-2 rounded-lg bg-amber-50 px-3 py-2 text-xs text-amber-900">
          Bu analizden sonra sınav verisi değişti.{canWrite && <> Güncel sonuçlara göre yorum için "Yeniden oluştur"u kullanın.</>}
        </p>
      )}

      {generate.isPending && <div className="no-print mt-3"><AiWaiting active>Gemini sınav sonuçlarını yorumluyor…</AiWaiting></div>}
      {!generate.isPending && lastNotes.length > 0 && analysis?.model && (
        <div className="no-print mt-3"><AiModelNote what="Bu analizde" model={analysis.model} notes={lastNotes} /></div>
      )}
      {generate.error && <div className="mt-3"><ErrorDetails error={generate.error} /></div>}

      {editing ? (
        <div className="mt-3 space-y-3">
          <label className="block">
            <span className="label">Genel değerlendirme</span>
            <textarea className="input min-h-[4.5rem]" value={summary} onChange={(ev) => setSummary(ev.target.value)} />
          </label>
          <label className="block">
            <span className="label">İyileştirme</span>
            <textarea className="input min-h-[4.5rem]" value={action} onChange={(ev) => setAction(ev.target.value)} />
          </label>
          {save.error && <ErrorDetails error={save.error} />}
          <div className="flex justify-end gap-2">
            <button className="btn-outline btn-sm" disabled={busy} onClick={() => setEditing(false)}>Vazgeç</button>
            <button className="btn-primary btn-sm" disabled={busy || !summary.trim()} onClick={() => save.mutate()}>Kaydet</button>
          </div>
        </div>
      ) : analysis ? (
        <div className="mt-3 grid gap-3 md:grid-cols-2 print:grid-cols-2 print:gap-2">
          <div className="rounded-xl bg-stone-50 px-4 py-3 print:px-2 print:py-1.5">
            <div className="text-xs font-semibold uppercase tracking-wide text-stone-500">Genel değerlendirme</div>
            <p className="mt-1 text-sm leading-relaxed text-stone-800 print:text-[10px]">{analysis.summary}</p>
          </div>
          <div className="rounded-xl bg-orange-50/60 px-4 py-3 print:px-2 print:py-1.5">
            <div className="text-xs font-semibold uppercase tracking-wide text-orange-700">İyileştirme</div>
            <p className="mt-1 text-sm leading-relaxed text-stone-800 print:text-[10px]">{analysis.action}</p>
          </div>
        </div>
      ) : (
        !generate.isPending && !generate.error && (
          <p className="no-print mt-3 text-sm text-stone-500">Henüz analiz oluşturulmadı.{canWrite && <> <b>Analiz oluştur</b> ile tek tıkla hazırlayın.</>}</p>
        )
      )}
      {analysis && <AiDisclaimer className="mt-2" />}
      {!aiEnabled && canWrite && <p className="no-print mt-2 text-xs text-stone-500">{AI_DISABLED_TEXT}</p>}
    </section>
  );
}

function BookletSwitch({ booklets, value, onChange }: { booklets: string[]; value: string; onChange: (b: string) => void }) {
  return (
    <div className="no-print inline-flex shrink-0 rounded-lg border border-stone-200 bg-stone-50 p-0.5 text-xs">
      {booklets.map((b) => (
        <button key={b} onClick={() => onChange(b)}
          className={`whitespace-nowrap rounded-md px-2.5 py-1 font-medium transition ${value === b ? "bg-white text-orange-700 shadow-sm" : "text-stone-500 hover:text-stone-800"}`}>
          {b === "Tümü" ? b : `${b} kitapçığı`}
        </button>
      ))}
    </div>
  );
}

// ------------------------------------------------------------------ şık kartları

function ChoiceCarousel({ questions, booklet, choices }: { questions: QuestionStat[]; booklet: string | null; choices: string[] }) {
  const ref = useRef<HTMLDivElement>(null);
  const scroll = (dir: number) => ref.current?.scrollBy({ left: dir * (ref.current.clientWidth * 0.8), behavior: "smooth" });

  return (
    <section className="card p-5">
      <div className="flex items-start justify-between gap-3">
        <div>
          <h2>Şıklara göre dağılım{booklet && <span className="ml-2 text-sm font-normal text-stone-400">{booklet}</span>}</h2>
          <p className="text-xs text-stone-500">Öğrencilerin her soruda hangi şıkka yöneldiği. Yeşil doğru şık; yanlış bir şık doğrudan çok seçildiyse kart kırmızı olur. İptal edilen (herkese doğru sayılan) sorular gri gösterilir.</p>
        </div>
        <div className="no-print flex gap-1">
          {[-1, 1].map((d) => (
            <button key={d} onClick={() => scroll(d)} aria-label={d < 0 ? "Önceki" : "Sonraki"}
              className="flex h-8 w-8 items-center justify-center rounded-lg border border-stone-200 bg-white text-stone-500 hover:border-orange-300 hover:text-orange-600">
              <svg viewBox="0 0 20 20" fill="currentColor" className={`h-4 w-4 ${d < 0 ? "rotate-180" : ""}`}><path fillRule="evenodd" clipRule="evenodd" d="M7.2 14.8a.75.75 0 0 1 0-1.06L10.94 10 7.2 6.26a.75.75 0 1 1 1.06-1.06l4.27 4.27a.75.75 0 0 1 0 1.06L8.26 14.8a.75.75 0 0 1-1.06 0Z" /></svg>
            </button>
          ))}
        </div>
      </div>

      {/* Ekranda yatay kaydırma; yazdırmada tüm sorular 10'lu ızgara */}
      <div ref={ref} className="-mx-1 mt-4 flex snap-x gap-3 overflow-x-auto px-1 pb-2 [scrollbar-width:thin] print:mx-0 print:mt-2 print:grid print:grid-cols-10 print:gap-1 print:overflow-visible print:p-0">
        {questions.map((q) => {
          const total = Object.values(q.choices).reduce((a, b) => a + b, 0) || 1;
          const correct = q.correctAnswer === "Tümü" ? choices : q.correctAnswer === "İptal" ? [] : q.correctAnswer.split("");
          const topWrong = choices.filter((c) => !correct.includes(c)).sort((a, b) => (q.choices[b] ?? 0) - (q.choices[a] ?? 0))[0];
          const voided = isVoided(q);
          const suspicious = !voided && topWrong && (q.choices[topWrong] ?? 0) > Math.max(...correct.map((c) => q.choices[c] ?? 0));
          const rows = [...choices, "Boş"];
          return (
            <div key={q.questionNo} className={`w-48 shrink-0 snap-start rounded-xl border p-3 print:w-auto print:break-inside-avoid print:rounded-md print:p-1 ${suspicious ? "border-red-200 bg-red-50/40" : "border-stone-200 bg-white"}`}>
              <div className="flex items-center justify-between">
                <span className="text-sm font-semibold text-stone-900 print:text-[8px]">{q.questionNo}<span className="print:hidden">. soru</span><span className="hidden print:inline">.</span></span>
                {voided ? (
                  <span className="rounded bg-stone-100 px-1.5 py-0.5 text-[11px] font-semibold text-stone-500 print:text-[7px]" title={q.correctAnswer === "İptal" ? "Değerlendirme dışı" : "Tüm öğrencilere doğru sayıldı"}>{q.correctAnswer === "İptal" ? "İptal" : "Herkese doğru"}</span>
                ) : (
                  <span className="flex items-center gap-1.5">
                    {isMultiKey(q) && <span className="rounded bg-stone-100 px-1.5 py-0.5 text-[10px] font-semibold text-stone-500 print:hidden" title={`${q.correctAnswer.split("").join(", ")} şıkları doğru kabul edildi`}>İptal · {q.correctAnswer.split("").join("/")}</span>}
                    <span className={`text-xs font-semibold tabular-nums print:text-[8px] ${q.correctRate < 40 ? "text-red-600" : "text-stone-500"}`}>%{fmt(q.correctRate, 0)}</span>
                  </span>
                )}
              </div>
              <div className="mt-2 space-y-1 print:mt-0.5 print:space-y-0">
                {rows.map((c) => {
                  const n = q.choices[c] ?? 0;
                  const pct = (n / total) * 100;
                  const isCorrect = !voided && correct.includes(c);
                  const color = voided ? "bg-stone-400" : isCorrect ? "bg-emerald-500" : c === topWrong && n > 0 ? "bg-orange-400" : "bg-stone-300";
                  return (
                    <div key={c} className="flex items-center gap-2 text-xs print:gap-0.5 print:text-[7px] print:leading-[10px]">
                      <span className={`w-7 shrink-0 font-semibold print:w-[13px] ${isCorrect ? "text-emerald-700" : "text-stone-500"}`}>{c}</span>
                      <span className="h-1.5 flex-1 rounded-full bg-stone-100 print:h-1">
                        <span className={`block h-1.5 rounded-full print:h-1 ${color}`} style={{ width: `${pct}%` }} />
                      </span>
                      <span className="w-8 shrink-0 text-right tabular-nums text-stone-500 print:w-[17px]">%{fmt(pct, 0)}</span>
                    </div>
                  );
                })}
              </div>
            </div>
          );
        })}
      </div>
    </section>
  );
}

// ------------------------------------------------------------------ öğrenci kıyaslama

const COLORS = ["#f97316", "#0ea5e9", "#8b5cf6", "#10b981", "#e11d48"];

function StudentCompare({ students, selected, onChange, mc, onHistory }: {
  students: ReportStudent[]; selected: string[]; onChange: (v: string[]) => void; mc: boolean;
  onHistory: (s: { studentNo: string; fullName: string }) => void;
}) {
  const chosen = selected.map((no) => students.find((s) => s.studentNo === no)!).filter(Boolean);
  const available = students.filter((s) => !selected.includes(s.studentNo));
  const questionCount = Math.max(0, ...chosen.map((s) => s.answers.length));

  const add = (no: string) => {
    if (!no || selected.includes(no) || selected.length >= 5) return;
    onChange([...selected, no]);
  };

  return (
    <section data-tour="rapor-ogrenci" className="card p-5">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2>Öğrenci bazında inceleme</h2>
          <p className="text-xs text-stone-500">Bir veya birden fazla öğrenci ekleyerek cevaplarını yan yana karşılaştırın (en fazla 5).</p>
        </div>
        <div className="no-print">
          <StudentPicker students={available} disabled={selected.length >= 5} onPick={add} />
        </div>
      </div>

      {chosen.length === 0 ? (
        <p className="mt-6 rounded-xl border border-dashed border-stone-200 py-8 text-center text-sm text-stone-400">Henüz öğrenci eklenmedi.</p>
      ) : (
        <>
          <div className="mt-4 flex flex-wrap gap-2">
            {chosen.map((s, i) => (
              <span key={s.studentNo} className="inline-flex items-center gap-2 rounded-full border border-stone-200 bg-white py-1 pl-2 pr-1 text-sm">
                <span className="h-2.5 w-2.5 rounded-full" style={{ background: COLORS[i % COLORS.length] }} />
                <span className="font-medium text-stone-900">{s.fullName}</span>
                <span className="text-xs text-stone-500">
                  {s.absent ? "Girmedi" : <>{fmt(s.finalScore)} puan{s.booklet && ` · Kit. ${s.booklet}`}{mc && ` · ${s.correct}D ${s.wrong}Y ${s.blank}B`}</>}
                </span>
                <HistoryButton onClick={() => onHistory({ studentNo: s.studentNo, fullName: s.fullName })} />
                <button className="no-print rounded-full p-1 text-stone-400 hover:bg-stone-100 hover:text-stone-700" aria-label="Çıkar"
                  onClick={() => onChange(selected.filter((x) => x !== s.studentNo))}>
                  <svg viewBox="0 0 20 20" fill="currentColor" className="h-3.5 w-3.5"><path d="M6.3 5.3a1 1 0 0 0-1.4 1.4L8.6 10l-3.7 3.3a1 1 0 1 0 1.4 1.4L10 11.4l3.3 3.3a1 1 0 0 0 1.4-1.4L11.4 10l3.3-3.3a1 1 0 0 0-1.4-1.4L10 8.6 6.3 5.3Z" /></svg>
                </button>
              </span>
            ))}
          </div>

          <div className="mt-1">
            {chosen.map((s, i) => !s.absent && s.outcomeScores?.length ? (
              <div key={s.studentNo} className="flex flex-wrap items-center gap-x-2">
                <span className="mt-2 inline-flex items-center gap-1.5 text-xs font-medium text-stone-700">
                  <span className="h-2 w-2 rounded-full" style={{ background: COLORS[i % COLORS.length] }} />{s.fullName}
                </span>
                <StudentOutcomeLine s={s} />
              </div>
            ) : null)}
          </div>
          {questionCount > 0 && <AnswerGrid chosen={chosen} questionCount={questionCount} mc={mc} />}
        </>
      )}
    </section>
  );
}

// ------------------------------------------------------------------ öğrenci seçici (arama + kitapçık grupları)

/** Türkçe karakterleri sadeleştirip küçük harfe çevirir: "IŞIK" ~ "isik". */
const foldTr = (t: string) =>
  t.toLocaleLowerCase("tr").replace(/[ıİ]/g, "i").replace(/ş/g, "s").replace(/ğ/g, "g").replace(/ü/g, "u").replace(/ö/g, "o").replace(/ç/g, "c");

function StudentPicker({ students, disabled, onPick }: { students: ReportStudent[]; disabled: boolean; onPick: (no: string) => void }) {
  const [q, setQ] = useState("");
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(0);
  const box = useRef<HTMLDivElement>(null);
  const list = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const close = (e: MouseEvent) => { if (box.current && !box.current.contains(e.target as Node)) setOpen(false); };
    document.addEventListener("mousedown", close);
    return () => document.removeEventListener("mousedown", close);
  }, []);

  // Kitapçığa göre gruplar (A, B, … sırasıyla), her grupta puana göre azalan; sınava girmeyenler en sonda
  const groups = useMemo(() => {
    const needle = foldTr(q.trim());
    const hits = students.filter((s) => !needle || s.studentNo.includes(needle) || foldTr(s.fullName).includes(needle));
    const by = new Map<string, ReportStudent[]>();
    for (const s of hits) {
      const key = s.absent ? "~girmedi" : s.booklet || "";
      (by.get(key) ?? by.set(key, []).get(key)!).push(s);
    }
    return [...by.entries()]
      .sort(([a], [b]) => (a === "~girmedi" ? 1 : 0) - (b === "~girmedi" ? 1 : 0) || a.localeCompare(b))
      .map(([key, items]) => ({
        key,
        title: key === "~girmedi" ? "Sınava girmeyenler" : key ? `${key} kitapçığı` : "Öğrenciler",
        // her grupta puana göre azalan (eşitlikte numara); girmeyenler numaraya göre
        items: items.sort((a, b) => (a.absent || b.absent ? 0 : b.finalScore - a.finalScore) || a.studentNo.localeCompare(b.studentNo)),
      }));
  }, [students, q]);
  const flat = groups.flatMap((g) => g.items);
  const showHeaders = groups.length > 1 || groups.some((g) => g.key !== "");

  useEffect(() => setActive(0), [q]);
  useEffect(() => {
    list.current?.querySelector<HTMLElement>(`[data-idx="${active}"]`)?.scrollIntoView({ block: "nearest" });
  }, [active]);

  const pick = (s?: ReportStudent) => {
    if (!s) return;
    onPick(s.studentNo);
    setQ("");
  };
  const onKey = (e: React.KeyboardEvent) => {
    if (e.key === "ArrowDown") { e.preventDefault(); setOpen(true); setActive((i) => Math.min(i + 1, flat.length - 1)); }
    else if (e.key === "ArrowUp") { e.preventDefault(); setActive((i) => Math.max(i - 1, 0)); }
    else if (e.key === "Enter") { e.preventDefault(); if (open) pick(flat[active]); }
    else if (e.key === "Escape") setOpen(false);
  };

  let idx = -1;
  return (
    <div ref={box} className="relative w-full sm:w-80">
      <div className={`flex items-center gap-2 rounded-xl border bg-white px-3 py-2 transition ${
        open ? "border-orange-300 ring-2 ring-orange-100" : "border-stone-200 hover:border-stone-300"} ${disabled ? "opacity-60" : ""}`}>
        <svg viewBox="0 0 20 20" fill="none" stroke="currentColor" strokeWidth={1.8} className="h-4 w-4 shrink-0 text-stone-400" aria-hidden>
          <circle cx="9" cy="9" r="5.5" /><path d="m13.5 13.5 3 3" strokeLinecap="round" />
        </svg>
        <input
          className="min-w-0 flex-1 bg-transparent text-sm text-stone-800 outline-none placeholder:text-stone-400"
          placeholder={disabled ? "En fazla 5 öğrenci seçilebilir" : "Öğrenci ekle: numara ya da ad ara…"}
          value={q} disabled={disabled}
          onChange={(e) => { setQ(e.target.value); setOpen(true); }}
          onFocus={() => setOpen(true)} onKeyDown={onKey}
          role="combobox" aria-expanded={open} aria-controls="student-picker-list" aria-autocomplete="list"
        />
        {q && <button className="rounded p-0.5 text-stone-400 hover:text-stone-700" aria-label="Aramayı temizle" onClick={() => setQ("")}>✕</button>}
      </div>

      {open && !disabled && (
        <div ref={list} id="student-picker-list" role="listbox"
          className="absolute right-0 z-30 mt-1.5 max-h-80 w-full overflow-y-auto rounded-xl border border-stone-200 bg-white py-1 shadow-xl shadow-stone-900/10">
          {flat.length === 0 && <div className="px-4 py-6 text-center text-sm text-stone-400">“{q}” ile eşleşen öğrenci yok.</div>}
          {groups.map((g) => (
            <div key={g.key} role="group" aria-label={g.title}>
              {showHeaders && (
                <div className="sticky top-0 z-10 flex items-center justify-between border-y border-stone-100 bg-stone-50/95 px-3 py-1.5 text-[11px] font-semibold uppercase tracking-wide text-stone-500 backdrop-blur first:border-t-0">
                  <span>{g.title}</span>
                  <span className="font-normal normal-case tracking-normal text-stone-400">{g.items.length} öğrenci</span>
                </div>
              )}
              {g.items.map((s) => {
                const i = ++idx;
                const on = i === active;
                return (
                  <button key={s.studentNo} type="button" role="option" aria-selected={on} data-idx={i}
                    onMouseEnter={() => setActive(i)} onMouseDown={(e) => e.preventDefault()} onClick={() => pick(s)}
                    className={`flex w-full items-center gap-3 px-3 py-2 text-left text-sm transition ${on ? "bg-orange-50" : ""}`}>
                    <span className="font-mono text-xs tabular-nums text-stone-500">{s.studentNo}</span>
                    <span className="min-w-0 flex-1 truncate text-stone-800">{s.fullName}</span>
                    <span className={`shrink-0 rounded-md px-1.5 py-0.5 text-xs font-medium tabular-nums ${
                      s.absent ? "bg-stone-100 text-stone-500" : s.finalScore < 50 ? "bg-red-50 text-red-700" : "bg-emerald-50 text-emerald-700"}`}>
                      {s.absent ? "G" : fmt(s.finalScore)}
                    </span>
                  </button>
                );
              })}
            </div>
          ))}
        </div>
      )}
    </div>
  );
}

const isOk = (st: string) => st === "Doğru" || st === "Tam";
const isBlank = (st: string) => st === "Boş" || st === "Sıfır";

function AnswerGrid({ chosen, questionCount, mc }: { chosen: ReportStudent[]; questionCount: number; mc: boolean }) {
  const answered = chosen.filter((s) => !s.absent && s.answers.length > 0);
  const canCompare = mc && answered.length >= 2;
  const sameBooklet = new Set(answered.map((s) => s.booklet ?? "")).size === 1;
  const n = answered.length;

  // Seçili öğrencilerin HEPSİNİN aynı şıkkı işaretlediği sorular (boşlar sayılmaz).
  const common = Array.from({ length: questionCount }, (_, q) => {
    if (!canCompare) return false;
    const g = answered[0].answers[q]?.given;
    return !!g && !!g.trim() && answered.every((s) => s.answers[q]?.given === g);
  });
  const commonCount = common.filter(Boolean).length;
  const commonWrong = common.filter((v, q) => v && answered.some((s) => !isOk(s.answers[q].status))).length;
  const who = n === 2 ? "iki öğrenci" : `${n} öğrencinin hepsi`;

  return (
    <>
      <div className="mt-4 grid grid-cols-2 gap-2 sm:grid-cols-4 md:grid-cols-6 lg:grid-cols-8 xl:grid-cols-10">
        {Array.from({ length: questionCount }, (_, q) => {
          const same = common[q];
          const single = chosen.length === 1 ? chosen[0].answers[q] : null;
          const tone = single
            ? isOk(single.status) ? "border-emerald-200 bg-emerald-50" : isBlank(single.status) ? "border-stone-200 bg-stone-50" : "border-red-200 bg-red-50"
            : same ? "border-violet-300 bg-violet-50 ring-1 ring-violet-200" : "border-stone-200 bg-white";
          return (
            <div key={q} className={`relative rounded-lg border px-2 py-1.5 text-center ${tone}`}
              title={same ? `Seçili ${who} bu soruda aynı şıkkı işaretledi` : undefined}>
              <div className="text-xs text-stone-500">{q + 1}. soru</div>
              {same && <span className="absolute right-1 top-1 rounded bg-violet-500 px-1 text-[10px] font-semibold leading-4 text-white">=</span>}
              <div className="mt-0.5 space-y-0.5">
                {chosen.map((s, i) => {
                  const a = s.answers[q];
                  if (!a) return <div key={s.studentNo} className="text-sm text-stone-300">—</div>;
                  const ok = isOk(a.status), blank = isBlank(a.status);
                  const color = ok ? "text-emerald-700" : blank ? "text-stone-400" : "text-red-600";
                  return (
                    <div key={s.studentNo} title={`${s.fullName}: ${a.status}`} className="flex items-center justify-center gap-1.5 text-sm">
                      {chosen.length > 1 && <span className="h-2 w-2 shrink-0 rounded-full" style={{ background: COLORS[i % COLORS.length] }} />}
                      {mc && (a.status === "Doğru" || a.status === "Yanlış" || a.status === "Boş") ? (
                        <span className={`font-mono font-semibold ${color}`}>
                          {a.given || "—"}{!ok && <span className="text-xs font-normal text-stone-500"> / {a.correct}</span>}
                        </span>
                      ) : (
                        <span className={`font-semibold tabular-nums ${color}`}>
                          {fmt(a.score)}<span className="text-xs font-normal text-stone-500"> / {fmt(a.maxPoints)}</span>
                        </span>
                      )}
                    </div>
                  );
                })}
              </div>
            </div>
          );
        })}
      </div>

      <div className="mt-3 flex flex-wrap gap-x-4 gap-y-1 text-xs text-stone-500">
        <span className="inline-flex items-center gap-1"><span className="h-2.5 w-2.5 rounded-sm bg-emerald-500" />Doğru</span>
        <span className="inline-flex items-center gap-1"><span className="h-2.5 w-2.5 rounded-sm bg-red-500" />Yanlış</span>
        <span className="inline-flex items-center gap-1"><span className="h-2.5 w-2.5 rounded-sm bg-stone-300" />Boş</span>
        {canCompare && (
          <span className="inline-flex items-center gap-1"><span className="rounded bg-violet-500 px-1 text-[10px] font-semibold leading-4 text-white">=</span>Seçili öğrencilerin hepsi aynı şıkkı işaretlemiş</span>
        )}
      </div>

      {canCompare && (
        <div className="mt-4 rounded-xl border border-violet-200 bg-violet-50/60 px-4 py-3 text-sm text-stone-700">
          <p>
            <b>{questionCount} sorunun {commonCount}'{suffix(commonCount)}</b> seçili {who} aynı cevabı vermiş
            {commonCount > 0 && (commonWrong > 0 ? <> (bunların <b>{commonWrong}</b> tanesi aynı yanlış cevap)</> : <> (hepsi doğru cevap)</>)}.
          </p>
          {!sameBooklet && <p className="mt-1 text-xs text-stone-500">Not: Seçili öğrenciler farklı kitapçıklarda.</p>}
        </div>
      )}
    </>
  );
}

/** Sayıya gelen iyelik + bulunma eki: 1'inde, 6'sında, 30'unda, 40'ında … */
function suffix(n: number) {
  if (n === 0) return "ında";
  if (n % 100 === 0) return "ünde";
  const ones = ["", "inde", "sinde", "ünde", "ünde", "inde", "sında", "sinde", "inde", "unda"];
  const tens = ["", "unda", "sinde", "unda", "ında", "sinde", "ında", "inde", "inde", "ında"];
  return n % 10 ? ones[n % 10] : tens[(n % 100) / 10];
}

function QuestionTip({ active, payload, mc, missing }: { active?: boolean; payload?: { payload: QuestionStat }[]; mc: boolean; missing?: Set<number> }) {
  if (!active || !payload?.length) return null;
  const q = payload[0].payload;
  return (
    <div className="rounded-lg border border-stone-200 bg-white px-3 py-2 text-xs shadow-lg">
      <div className="font-semibold text-stone-900">{q.questionNo}. soru</div>
      {missing?.has(q.questionNo) ? (
        <div className="text-amber-700">Diğer kitapçıklarla eşleştirilmedi; analiz yapılmadı.</div>
      ) : mc && isVoided(q) ? (
        <div className="max-w-52 text-stone-600">{q.correctAnswer === "İptal" ? "İptal edilen soru: değerlendirme dışı, puanı kalan sorulara dağıtıldı." : "Herkese doğru sayılan soru. %100 gerçek başarıyı göstermez."}</div>
      ) : mc ? (
        <>
          <div className="text-stone-600">Doğru cevap: <b>{q.correctAnswer.split("").join(", ")}</b>{isMultiKey(q) && <span className="text-stone-400"> (iptal, birden fazla doğru)</span>}</div>
          <div className="text-stone-600">Doğru oranı: <b>%{fmt(q.correctRate, 1)}</b></div>
        </>
      ) : (
        <>
          <div className="text-stone-600">Ortalama: <b>{fmt(q.averageScore)}</b> / {fmt(q.maxPoints)}</div>
          <div className="text-stone-600">Başarı: <b>%{fmt(q.correctRate, 1)}</b></div>
        </>
      )}
    </div>
  );
}

/** Aynı anda en fazla bu kadar soru görünür (dar ekranda soru başına en az CHART_MIN_BAR px); fazlası yatay kaydırılır. */
const CHART_WINDOW = 50;
const CHART_MIN_BAR = 13;
const CHART_H = 208;          // h-52
const CHART_TOP = 16;         // BarChart margin.top
const CHART_XAXIS = 30;       // XAxis varsayılan yüksekliği

/**
 * Soru bazlı başarı grafiği. Soru sayısı 50'yi aşarsa grafik genişler ve yatay kaydırılır;
 * yüzde ekseni solda sabit kalır. Yazdırırken tüm sorular sayfaya sığdırılır.
 */
function QuestionChart({ questions, mc, missing, resetKey }: { questions: QuestionStat[]; mc: boolean; missing: Set<number>; resetKey: string }) {
  const scroller = useRef<HTMLDivElement>(null);
  const [edge, setEdge] = useState({ left: false, right: false });
  const n = questions.length;
  const [boxW, setBoxW] = useState(0);
  useEffect(() => {
    const el = scroller.current;
    if (!el) return;
    const ro = new ResizeObserver(() => setBoxW(el.clientWidth));
    ro.observe(el);
    return () => ro.disconnect();
  }, []);
  const windowSize = boxW ? Math.max(10, Math.min(CHART_WINDOW, Math.floor(boxW / CHART_MIN_BAR))) : CHART_WINDOW;
  const scrolls = n > windowSize;
  const plotH = CHART_H - CHART_TOP - CHART_XAXIS;

  const update = () => {
    const el = scroller.current;
    if (!el) return;
    setEdge({ left: el.scrollLeft > 2, right: el.scrollLeft + el.clientWidth < el.scrollWidth - 2 });
  };
  useEffect(() => {
    if (scroller.current) scroller.current.scrollLeft = 0;
    update();
    window.addEventListener("resize", update);
    return () => window.removeEventListener("resize", update);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [resetKey, n]);
  const page = (dir: 1 | -1) => {
    const el = scroller.current;
    if (el) el.scrollBy({ left: dir * el.clientWidth * 0.9, behavior: "smooth" });
  };

  // Görünen aralık: "1–50 / 80"
  const [range, setRange] = useState("");
  useEffect(() => {
    const el = scroller.current;
    if (!el || !scrolls) { setRange(""); return; }
    const calc = () => {
      const per = el.scrollWidth / n;
      const a = Math.min(n - 1, Math.round(el.scrollLeft / per));
      const b = Math.min(n, Math.round((el.scrollLeft + el.clientWidth) / per));
      setRange(`${questions[a]?.questionNo}–${questions[b - 1]?.questionNo}`);
    };
    calc();
    el.addEventListener("scroll", calc, { passive: true });
    return () => el.removeEventListener("scroll", calc);
  }, [questions, n, scrolls, windowSize]);

  return (
    <div className="mt-3">
      <div className="flex">
        {/* Sabit yüzde ekseni */}
        <div className="relative w-9 shrink-0" style={{ height: CHART_H }} aria-hidden>
          {[0, 25, 50, 75, 100].map((v) => (
            <span key={v} className="absolute right-1.5 -translate-y-1/2 text-[11px] tabular-nums text-stone-400"
              style={{ top: CHART_TOP + (1 - v / 100) * plotH }}>%{v}</span>
          ))}
        </div>
        <div className="relative min-w-0 flex-1">
          <div ref={scroller} onScroll={update}
            className="overflow-x-auto overflow-y-hidden [scrollbar-width:thin] print:overflow-visible">
            <div style={{ width: scrolls ? `${(n / windowSize) * 100}%` : "100%", height: CHART_H }} className="print:!w-full">
              <ResponsiveContainer width="100%" height="100%">
                <BarChart data={questions} margin={{ top: CHART_TOP, right: 4, left: 0, bottom: 0 }}>
                  <CartesianGrid vertical={false} stroke={GRID} />
                  <XAxis dataKey="questionNo" height={CHART_XAXIS} tick={{ fontSize: 10, fill: "#78716c" }} axisLine={{ stroke: "#e7e5e4" }} tickLine={false} interval={0} />
                  <YAxis hide domain={[0, 100]} ticks={[0, 25, 50, 75, 100]} />
                  <ReTooltip cursor={{ fill: "rgba(96,165,250,0.12)" }} content={<QuestionTip mc={mc} missing={missing} />} />
                  <Bar dataKey="correctRate" radius={[3, 3, 0, 0]} maxBarSize={22} isAnimationActive={false}>
                    {questions.map((q) => <Cell key={q.questionNo} fill={missing.has(q.questionNo) ? "#d6d3d1" : mc && isVoided(q) ? VOID : q.correctRate < 40 ? LOW : BAR} />)}
                  </Bar>
                </BarChart>
              </ResponsiveContainer>
            </div>
          </div>
          {/* Kenarlarda devam olduğunu gösteren solma */}
          {edge.left && <div className="pointer-events-none absolute inset-y-0 left-0 w-6 bg-gradient-to-r from-white print:hidden" />}
          {edge.right && <div className="pointer-events-none absolute inset-y-0 right-0 w-6 bg-gradient-to-l from-white print:hidden" />}
        </div>
      </div>
      {scrolls && (
        <div className="no-print mt-2 flex items-center justify-end gap-2 text-xs text-stone-500">
          <span className="mr-auto pl-9">Sağa sola kaydırarak diğer sorulara bakabilirsiniz.</span>
          <span className="whitespace-nowrap tabular-nums">{range} / {n}</span>
          <button className="btn-outline btn-sm px-2" disabled={!edge.left} onClick={() => page(-1)} aria-label="Önceki sorular">‹</button>
          <button className="btn-outline btn-sm px-2" disabled={!edge.right} onClick={() => page(1)} aria-label="Sonraki sorular">›</button>
        </div>
      )}
    </div>
  );
}
