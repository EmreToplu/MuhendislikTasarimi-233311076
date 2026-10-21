import { useMemo, useRef, useState } from "react";
import { Link, useParams } from "react-router-dom";
import { useQuery } from "@tanstack/react-query";
import { Bar, BarChart, CartesianGrid, Cell, ResponsiveContainer, Tooltip as ReTooltip, XAxis, YAxis } from "recharts";
import { api, download } from "../api/client";
import type { QuestionStat, Report, ReportStudent } from "../api/types";
import { errorText, useToast } from "../components/feedback";
import { ErrorText, Logo, Spinner, StatTile } from "../components/ui";
import { examTypeLabel, fmt, methodLabel } from "../lib/labels";

const BAR = "#f97316";   // normal
const LOW = "#dc2626";   // zor soru (doğru oranı %40 altı)
const GRID = "#f1f0ef";
const CHOICES = ["A", "B", "C", "D", "E"];

/** Sınav sonuç raporu */
export default function ReportPage() {
  const { examId } = useParams();
  const toast = useToast();
  const report = useQuery({ queryKey: ["report", examId], queryFn: () => api.get<Report>(`/exams/${examId}/report`), staleTime: 0 });
  const [booklet, setBooklet] = useState<string | null>(null);
  const [compare, setCompare] = useState<string[]>([]);
  const [downloading, setDownloading] = useState(false);

  const r = report.data;
  const bk = useMemo(() => r?.booklets.find((b) => b.booklet === booklet) ?? r?.booklets[0], [r, booklet]);

  if (report.isLoading) return <Spinner />;
  if (report.error) return <ErrorText error={report.error} />;
  const e = r!.exam;
  const isMc = e.method === "MultipleChoice";
  const s = r!.summary;
  const total = s.count + r!.absentCount;

  const excel = async () => {
    setDownloading(true);
    try {
      await download(`/exams/${e.id}/report.xlsx`, `${e.courseCode}_${examTypeLabel[e.type]}_Analiz.xlsx`);
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setDownloading(false);
    }
  };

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
          <h1>{examTypeLabel[e.type]} Sınavı Sonuç Raporu</h1>
          <p className="mt-1 text-sm text-stone-500">{e.courseCode} · {e.courseName} · {e.academicYear} · {methodLabel[e.method]} · {e.questionCount} soru</p>
        </div>
        <div className="no-print flex gap-2">
          <button className="btn-outline" onClick={() => window.print()}>
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4">
              <path d="M7 9V3h10v6M7 18H5a2 2 0 0 1-2-2v-5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v5a2 2 0 0 1-2 2h-2M7 14h10v7H7z" />
            </svg>
            Yazdır
          </button>
          <button className="btn-primary" onClick={excel} disabled={downloading}>
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4">
              <path d="M12 3v12m0 0 4-4m-4 4-4-4M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-2" />
            </svg>
            {downloading ? "Hazırlanıyor…" : "Excel indir"}
          </button>
        </div>
      </div>

      {/* Özet */}
      <div className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-5">
        <StatTile label="Sınava katılan" value={s.count} sub={`/${total}`} />
        <StatTile label="Ortalama" value={fmt(s.mean)} />
        <StatTile label="Medyan" value={fmt(s.median)} />
        <StatTile label="Std. sapma" value={fmt(s.stdDev)} />
        <StatTile label="Min / Max" value={<>{fmt(s.min)}<span className="mx-1 text-stone-300">/</span>{fmt(s.max)}</>} />
      </div>

      {/* Grafikler yan yana */}
      <div className="grid gap-4 lg:grid-cols-2">
        <section className="card p-5">
          <h2>Puan dağılımı</h2>
          <p className="text-xs text-stone-500">Öğrencilerin hangi puan aralığında yığıldığı</p>
          <div className="mt-3 h-52">
            <ResponsiveContainer width="100%" height="100%">
              <BarChart data={r!.histogram} margin={{ top: 16, right: 4, left: -24, bottom: 0 }}>
                <CartesianGrid vertical={false} stroke={GRID} />
                <XAxis dataKey="label" tick={{ fontSize: 11, fill: "#78716c" }} axisLine={{ stroke: "#e7e5e4" }} tickLine={false} interval={0} />
                <YAxis allowDecimals={false} tick={{ fontSize: 11, fill: "#a8a29e" }} axisLine={false} tickLine={false} />
                <ReTooltip cursor={{ fill: "rgba(249,115,22,0.08)" }} contentStyle={{ borderRadius: 8, border: "1px solid #e7e5e4", fontSize: 12 }} itemStyle={{ color: "#57534e" }} formatter={(v: number) => [`${v} öğrenci`, "Sayı"]} labelFormatter={(l) => `Puan ${l}`} />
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
                </p>
              </div>
              {r!.booklets.length > 1 && <BookletSwitch booklets={r!.booklets.map((b) => b.booklet)} value={bk.booklet} onChange={setBooklet} />}
            </div>
            <div className="mt-3 h-52">
              <ResponsiveContainer width="100%" height="100%">
                <BarChart data={bk.questions} margin={{ top: 16, right: 4, left: -24, bottom: 0 }}>
                  <CartesianGrid vertical={false} stroke={GRID} />
                  <XAxis dataKey="questionNo" tick={{ fontSize: 10, fill: "#78716c" }} axisLine={{ stroke: "#e7e5e4" }} tickLine={false} interval={0} />
                  <YAxis domain={[0, 100]} ticks={[0, 25, 50, 75, 100]} tickFormatter={(v) => `%${v}`} tick={{ fontSize: 11, fill: "#a8a29e" }} axisLine={false} tickLine={false} />
                  <ReTooltip cursor={{ fill: "rgba(249,115,22,0.08)" }} content={<QuestionTip mc={isMc} />} />
                  <Bar dataKey="correctRate" radius={[3, 3, 0, 0]} maxBarSize={22} isAnimationActive={false}>
                    {bk.questions.map((q) => <Cell key={q.questionNo} fill={q.correctRate < 40 ? LOW : BAR} />)}
                  </Bar>
                </BarChart>
              </ResponsiveContainer>
            </div>
          </section>
        )}
      </div>

      {/* Şık dağılımı: kayan kartlar */}
      {isMc && bk && <ChoiceCarousel questions={bk.questions} booklet={r!.booklets.length > 1 ? bk.booklet : null} />}

      {/* Öğrenme çıktıları */}
      {r!.outcomes.length > 0 && (
        <section className="card p-5">
          <h2>Öğrenme çıktısı başarısı</h2>
          <p className="text-xs text-stone-500">Her çıktıyı ölçen soruların ortalama başarı oranı{r!.booklets.length > 1 && " · soru numaraları A kitapçığına göre"}</p>
          <div className="mt-4 space-y-3">
            {r!.outcomes.map((o) => (
              <div key={o.code} className="grid grid-cols-[3.5rem_minmax(0,1fr)_3.5rem] items-center gap-3">
                <span className="badge justify-center bg-orange-50 text-orange-700">{o.code}</span>
                <div>
                  <div className="text-sm text-stone-800">{o.description}</div>
                  <div className="mt-1.5 h-1.5 rounded-full bg-stone-100">
                    <div className="h-1.5 rounded-full" style={{ width: `${Math.min(100, o.successRate)}%`, background: o.successRate < 40 ? LOW : BAR }} />
                  </div>
                  <div className="mt-1 text-xs text-stone-400">Sorular: {o.questions.join(", ")}</div>
                </div>
                <span className="text-right text-sm font-semibold tabular-nums text-stone-900">%{fmt(o.successRate, 1)}</span>
              </div>
            ))}
          </div>
        </section>
      )}

      <StudentCompare students={r!.students} selected={compare} onChange={setCompare} mc={isMc} />
    </div>
  );
}

function BookletSwitch({ booklets, value, onChange }: { booklets: string[]; value: string; onChange: (b: string) => void }) {
  return (
    <div className="no-print inline-flex rounded-lg border border-stone-200 bg-stone-50 p-0.5 text-xs">
      {booklets.map((b) => (
        <button key={b} onClick={() => onChange(b)}
          className={`rounded-md px-2.5 py-1 font-medium transition ${value === b ? "bg-white text-orange-700 shadow-sm" : "text-stone-500 hover:text-stone-800"}`}>
          {b} kitapçığı
        </button>
      ))}
    </div>
  );
}

// ------------------------------------------------------------------ şık kartları

function ChoiceCarousel({ questions, booklet }: { questions: QuestionStat[]; booklet: string | null }) {
  const ref = useRef<HTMLDivElement>(null);
  const scroll = (dir: number) => ref.current?.scrollBy({ left: dir * (ref.current.clientWidth * 0.8), behavior: "smooth" });

  return (
    <section className="card p-5">
      <div className="flex items-start justify-between gap-3">
        <div>
          <h2>Şıklara göre dağılım{booklet && <span className="ml-2 text-sm font-normal text-stone-400">{booklet} kitapçığı</span>}</h2>
          <p className="text-xs text-stone-500">Öğrencilerin her soruda hangi şıkka yöneldiği. Yeşil doğru şık; yanlış bir şık doğrudan çok seçildiyse kart işaretlenir.</p>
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

      <div ref={ref} className="-mx-1 mt-4 flex snap-x gap-3 overflow-x-auto px-1 pb-2 [scrollbar-width:thin]">
        {questions.map((q) => {
          const total = Object.values(q.choices).reduce((a, b) => a + b, 0) || 1;
          const correct = q.correctAnswer === "Tümü" ? CHOICES : q.correctAnswer.split("");
          const topWrong = CHOICES.filter((c) => !correct.includes(c)).sort((a, b) => (q.choices[b] ?? 0) - (q.choices[a] ?? 0))[0];
          const suspicious = topWrong && (q.choices[topWrong] ?? 0) > Math.max(...correct.map((c) => q.choices[c] ?? 0));
          const rows = [...CHOICES, "Boş"];
          return (
            <div key={q.questionNo} className={`w-48 shrink-0 snap-start rounded-xl border p-3 ${suspicious ? "border-red-200 bg-red-50/40" : "border-stone-200 bg-white"}`}>
              <div className="flex items-center justify-between">
                <span className="text-sm font-semibold text-stone-900">{q.questionNo}. soru</span>
                <span className={`text-xs font-semibold tabular-nums ${q.correctRate < 40 ? "text-red-600" : "text-stone-500"}`}>%{fmt(q.correctRate, 0)}</span>
              </div>
              {suspicious && <div className="mt-0.5 text-[11px] text-red-600">Yanlış şık daha çok seçildi</div>}
              <div className="mt-2 space-y-1">
                {rows.map((c) => {
                  const n = q.choices[c] ?? 0;
                  const pct = (n / total) * 100;
                  const isCorrect = correct.includes(c);
                  const color = isCorrect ? "bg-emerald-500" : c === topWrong && n > 0 ? "bg-orange-400" : "bg-stone-300";
                  return (
                    <div key={c} className="flex items-center gap-2 text-xs">
                      <span className={`w-7 shrink-0 font-semibold ${isCorrect ? "text-emerald-700" : "text-stone-500"}`}>{c}</span>
                      <span className="h-1.5 flex-1 rounded-full bg-stone-100">
                        <span className={`block h-1.5 rounded-full ${color}`} style={{ width: `${pct}%` }} />
                      </span>
                      <span className="w-8 shrink-0 text-right tabular-nums text-stone-500">%{fmt(pct, 0)}</span>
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

function StudentCompare({ students, selected, onChange, mc }: {
  students: ReportStudent[]; selected: string[]; onChange: (v: string[]) => void; mc: boolean;
}) {
  const [pick, setPick] = useState("");
  const chosen = selected.map((no) => students.find((s) => s.studentNo === no)!).filter(Boolean);
  const available = students.filter((s) => !selected.includes(s.studentNo));
  const questionCount = Math.max(0, ...chosen.map((s) => s.answers.length));

  const add = (no: string) => {
    if (!no || selected.includes(no) || selected.length >= 5) return;
    onChange([...selected, no]);
    setPick("");
  };

  return (
    <section className="card p-5">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2>Öğrenci bazında inceleme</h2>
          <p className="text-xs text-stone-500">Bir veya birden fazla öğrenci ekleyerek cevaplarını yan yana karşılaştırın (en fazla 5).</p>
        </div>
        <div className="no-print flex gap-2">
          <select className="input w-72" value={pick} onChange={(e) => add(e.target.value)} disabled={selected.length >= 5}>
            <option value="">{selected.length >= 5 ? "En fazla 5 öğrenci" : "+ Öğrenci ekle…"}</option>
            {available.map((x) => (
              <option key={x.studentNo} value={x.studentNo}>{x.studentNo} · {x.fullName} — {x.absent ? "Girmedi" : fmt(x.finalScore)}</option>
            ))}
          </select>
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
                <button className="no-print rounded-full p-1 text-stone-400 hover:bg-stone-100 hover:text-stone-700" aria-label="Çıkar"
                  onClick={() => onChange(selected.filter((x) => x !== s.studentNo))}>
                  <svg viewBox="0 0 20 20" fill="currentColor" className="h-3.5 w-3.5"><path d="M6.3 5.3a1 1 0 0 0-1.4 1.4L8.6 10l-3.7 3.3a1 1 0 1 0 1.4 1.4L10 11.4l3.3 3.3a1 1 0 0 0 1.4-1.4L11.4 10l3.3-3.3a1 1 0 0 0-1.4-1.4L10 8.6 6.3 5.3Z" /></svg>
                </button>
              </span>
            ))}
          </div>

          {questionCount > 0 && <AnswerGrid chosen={chosen} questionCount={questionCount} mc={mc} />}
        </>
      )}
    </section>
  );
}

const isOk = (st: string) => st === "Doğru" || st === "Tam";
const isBlank = (st: string) => st === "Boş" || st === "Sıfır";

/** İki öğrencinin aynı cevabı verdiği sorular (boş bırakılanlar sayılmaz). */
function sameAnswers(a: ReportStudent, b: ReportStudent) {
  let same = 0, sameWrong = 0;
  const n = Math.min(a.answers.length, b.answers.length);
  for (let q = 0; q < n; q++) {
    const x = a.answers[q], y = b.answers[q];
    if (x.given && x.given.trim() && x.given === y.given) {
      same++;
      if (!isOk(x.status)) sameWrong++;
    }
  }
  return { same, sameWrong, total: n };
}

function AnswerGrid({ chosen, questionCount, mc }: { chosen: ReportStudent[]; questionCount: number; mc: boolean }) {
  const answered = chosen.filter((s) => !s.absent && s.answers.length > 0);
  const booklets = new Set(answered.map((s) => s.booklet ?? ""));
  const canCompare = mc && answered.length >= 2;
  const allSameBooklet = booklets.size === 1;

  // Aynı kitapçıktaki en az iki öğrencinin aynı şıkkı işaretlediği sorular (boşlar sayılmaz)
  const matches = Array.from({ length: questionCount }, (_, q) => {
    const set = new Set<string>();
    if (!canCompare) return set;
    for (const x of answered)
      for (const y of answered) {
        if (x === y || (x.booklet ?? "") !== (y.booklet ?? "")) continue;
        const g = x.answers[q]?.given;
        if (g && g.trim() && g === y.answers[q]?.given) set.add(x.studentNo);
      }
    return set;
  });
  const sameIdx = matches.map((m) => allSameBooklet && m.size === answered.length && answered.length >= 2);
  const sameCount = sameIdx.filter(Boolean).length;
  const sameWrongCount = sameIdx.filter((v, q) => v && !isOk(answered[0].answers[q].status)).length;

  const pairs: { a: ReportStudent; b: ReportStudent; ia: number; ib: number; r: ReturnType<typeof sameAnswers> }[] = [];
  if (canCompare && !(allSameBooklet && answered.length === 2)) {
    for (let i = 0; i < answered.length; i++)
      for (let j = i + 1; j < answered.length; j++)
        if ((answered[i].booklet ?? "") === (answered[j].booklet ?? ""))
          pairs.push({ a: answered[i], b: answered[j], ia: chosen.indexOf(answered[i]), ib: chosen.indexOf(answered[j]), r: sameAnswers(answered[i], answered[j]) });
  }

  return (
    <>
      <div className="mt-4 grid grid-cols-2 gap-2 sm:grid-cols-4 md:grid-cols-6 lg:grid-cols-8 xl:grid-cols-10">
        {Array.from({ length: questionCount }, (_, q) => {
          const same = sameIdx[q];
          const partial = !same && matches[q].size > 0;
          const single = chosen.length === 1 ? chosen[0].answers[q] : null;
          const tone = single
            ? isOk(single.status) ? "border-emerald-200 bg-emerald-50" : isBlank(single.status) ? "border-stone-200 bg-stone-50" : "border-red-200 bg-red-50"
            : same ? "border-violet-300 bg-violet-50 ring-1 ring-violet-200" : partial ? "border-violet-200 bg-white" : "border-stone-200 bg-white";
          return (
            <div key={q} className={`relative rounded-lg border px-2 py-1.5 text-center ${tone}`}
              title={same ? "Seçili öğrencilerin hepsi bu soruda aynı şıkkı işaretledi" : partial ? "Bazı öğrenciler bu soruda aynı şıkkı işaretledi" : undefined}>
              <div className="text-xs text-stone-500">{q + 1}. soru</div>
              {(same || partial) && (
                <span className={`absolute right-1 top-1 rounded px-1 text-[10px] font-semibold leading-4 ${same ? "bg-violet-500 text-white" : "bg-violet-100 text-violet-700"}`}>=</span>
              )}
              <div className="mt-0.5 space-y-0.5">
                {chosen.map((s, i) => {
                  const a = s.answers[q];
                  if (!a) return <div key={s.studentNo} className="text-sm text-stone-300">—</div>;
                  const ok = isOk(a.status), blank = isBlank(a.status);
                  const color = ok ? "text-emerald-700" : blank ? "text-stone-400" : "text-red-600";
                  return (
                    <div key={s.studentNo} title={`${s.fullName}: ${a.status}`}
                      className={`mx-auto flex w-fit items-center justify-center gap-1.5 rounded px-1.5 text-sm ${partial && matches[q].has(s.studentNo) ? "bg-violet-100" : ""}`}>
                      {chosen.length > 1 && <span className="h-2 w-2 shrink-0 rounded-full" style={{ background: COLORS[i % COLORS.length] }} />}
                      {mc ? (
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
        <span className="inline-flex items-center gap-1"><span className="h-2.5 w-2.5 rounded-sm bg-red-500" />Yanlış (/ doğru cevap)</span>
        <span className="inline-flex items-center gap-1"><span className="h-2.5 w-2.5 rounded-sm bg-stone-300" />Boş</span>
        {canCompare && allSameBooklet && (
          <span className="inline-flex items-center gap-1"><span className="rounded bg-violet-500 px-1 text-[10px] font-semibold leading-4 text-white">=</span>Hepsi aynı şıkkı işaretlemiş</span>
        )}
        {canCompare && (answered.length > 2 || !allSameBooklet) && (
          <span className="inline-flex items-center gap-1"><span className="rounded bg-violet-100 px-1 text-[10px] font-semibold leading-4 text-violet-700">=</span>Bazıları aynı (vurgulu olanlar)</span>
        )}
      </div>

      {canCompare && (
        <div className="mt-4 rounded-xl border border-violet-200 bg-violet-50/60 px-4 py-3 text-sm text-stone-700">
          {allSameBooklet ? (
            <p>
              <b>{questionCount} sorunun {sameCount}'{suffix(sameCount)}</b> seçili {answered.length === 2 ? "iki" : answered.length} öğrenci aynı cevabı vermiş
              {sameCount > 0 && <> (bunların <b>{sameWrongCount}</b> tanesi aynı yanlış cevap)</>}.
            </p>
          ) : (
            <p>Seçili öğrenciler farklı kitapçıklarda; soru sıraları farklı olduğu için yalnızca aynı kitapçıktaki öğrenciler karşılaştırılır.{pairs.length === 0 && " Aynı kitapçıkta karşılaştırılacak öğrenci yok."}</p>
          )}
          {pairs.length > 0 && (
            <ul className="mt-2 space-y-1">
              {pairs.map(({ a, b, ia, ib, r }) => (
                <li key={a.studentNo + b.studentNo} className="flex flex-wrap items-center gap-1.5">
                  <span className="h-2 w-2 rounded-full" style={{ background: COLORS[ia % COLORS.length] }} />{a.fullName}
                  <span className="text-stone-400">–</span>
                  <span className="h-2 w-2 rounded-full" style={{ background: COLORS[ib % COLORS.length] }} />{b.fullName}:
                  <span><b>{r.total} sorunun {r.same}'{suffix(r.same)}</b> aynı{r.same > 0 && <> ({r.sameWrong} aynı yanlış)</>}</span>
                </li>
              ))}
            </ul>
          )}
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

function QuestionTip({ active, payload, mc }: { active?: boolean; payload?: { payload: QuestionStat }[]; mc: boolean }) {
  if (!active || !payload?.length) return null;
  const q = payload[0].payload;
  return (
    <div className="rounded-lg border border-stone-200 bg-white px-3 py-2 text-xs shadow-lg">
      <div className="font-semibold text-stone-900">{q.questionNo}. soru</div>
      {mc ? (
        <>
          <div className="text-stone-600">Doğru cevap: <b>{q.correctAnswer}</b></div>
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
