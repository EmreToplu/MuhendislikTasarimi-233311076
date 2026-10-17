import { useMemo, useState } from "react";
import { Link, useParams } from "react-router-dom";
import { useQuery } from "@tanstack/react-query";
import { Bar, BarChart, CartesianGrid, Cell, ResponsiveContainer, Tooltip as ReTooltip, XAxis, YAxis } from "recharts";
import { api, download } from "../api/client";
import type { QuestionStat, Report } from "../api/types";
import { ErrorText, Logo, PageHeader, Spinner, StatTile } from "../components/ui";
import { examTypeLabel, fmt, methodLabel } from "../lib/labels";

const INK = "#2b2a29";
const LOW = "#c2410c"; // zor sorular (doğru oranı %40 altı)
const GRID = "#e7e5e4";
const CHOICES = ["A", "B", "C", "D", "E", "Boş", "Geçersiz"];

/** Sınav sonuç raporu + "Hangi soru zor geldi?" analizi. */
export default function ReportPage() {
  const { examId } = useParams();
  const report = useQuery({ queryKey: ["report", examId], queryFn: () => api.get<Report>(`/exams/${examId}/report`), staleTime: 0 });
  const [booklet, setBooklet] = useState<string | null>(null);
  const [studentNo, setStudentNo] = useState("");
  const [dlError, setDlError] = useState<unknown>(null);

  const r = report.data;
  const bk = useMemo(() => r?.booklets.find((b) => b.booklet === booklet) ?? r?.booklets[0], [r, booklet]);

  if (report.isLoading) return <Spinner />;
  if (report.error) return <ErrorText error={report.error} />;
  const e = r!.exam;
  const isMc = e.method === "MultipleChoice";
  const s = r!.summary;
  const student = r!.students.find((x) => x.studentNo === studentNo);
  const hardest = bk ? [...bk.questions].sort((a, b) => a.correctRate - b.correctRate).slice(0, 3) : [];

  const excel = async () => {
    setDlError(null);
    try {
      await download(`/exams/${e.id}/report.xlsx`, `${e.courseCode}_${examTypeLabel[e.type]}_Rapor.xlsx`);
    } catch (err) {
      setDlError(err);
    }
  };

  return (
    <div className="space-y-6">
      <div className="no-print">
        <Link to={`/ders/${e.courseId}`} className="text-sm text-stone-500 hover:underline">← {e.courseCode} · {e.courseName}</Link>
      </div>

      {/* Yazdırmada görünen başlık */}
      <div className="hidden items-center gap-3 print:flex">
        <Logo size={56} />
        <div>
          <div className="font-semibold">Selçuk Üniversitesi · Sınav Sonuç Raporu</div>
          <div className="text-sm">{e.courseCode} {e.courseName} · {e.academicYear}</div>
        </div>
      </div>

      <PageHeader
        title={`${examTypeLabel[e.type]} Sınavı Sonuç Raporu`}
        subtitle={`${e.courseCode} · ${e.courseName} · ${e.academicYear} · ${methodLabel[e.method]} · ${e.questionCount} soru`}
        actions={
          <div className="no-print flex gap-2">
            <Link to={`/sinav/${e.id}`} className="btn-outline">Sınavı düzenle</Link>
            <button className="btn-outline" onClick={() => window.print()}>🖨 Yazdır</button>
            <button className="btn-primary" onClick={excel}>⬇ Excel indir</button>
          </div>
        }
      />
      <ErrorText error={dlError} />

      {/* Özet */}
      <div className="grid grid-cols-2 gap-3 md:grid-cols-3 lg:grid-cols-6">
        <StatTile label="Ortalama" value={fmt(s.mean)} hint={`${s.count} öğrenci girdi`} />
        <StatTile label="Medyan" value={fmt(s.median)} />
        <StatTile label="Standart sapma" value={fmt(s.stdDev)} />
        <StatTile label="En düşük" value={fmt(s.min)} />
        <StatTile label="En yüksek" value={fmt(s.max)} />
        <StatTile label="Girmeyen" value={r!.absentCount} hint="G" />
      </div>

      {/* Puan dağılımı */}
      <section className="card p-5">
        <h2>Puan dağılımı</h2>
        <p className="text-sm text-stone-500">Öğrencilerin hangi puan aralığında yığıldığı</p>
        <div className="mt-4 h-64">
          <ResponsiveContainer width="100%" height="100%">
            <BarChart data={r!.histogram} margin={{ top: 16, right: 8, left: -16, bottom: 0 }}>
              <CartesianGrid vertical={false} stroke={GRID} />
              <XAxis dataKey="label" tick={{ fontSize: 12, fill: "#57534e" }} axisLine={{ stroke: GRID }} tickLine={false} />
              <YAxis allowDecimals={false} tick={{ fontSize: 12, fill: "#57534e" }} axisLine={false} tickLine={false} />
              <ReTooltip cursor={{ fill: "rgba(249,199,28,0.15)" }} formatter={(v: number) => [`${v} öğrenci`, "Sayı"]} labelFormatter={(l) => `Puan ${l}`} />
              <Bar dataKey="count" fill={INK} animationDuration={400} radius={[4, 4, 0, 0]} maxBarSize={56} label={{ position: "top", fontSize: 11, fill: "#57534e", formatter: (v: number) => (v ? v : "") }} />
            </BarChart>
          </ResponsiveContainer>
        </div>
      </section>

      {/* Hangi soru zor geldi? */}
      {bk && (
        <section className="card p-5">
          <div className="flex flex-wrap items-start justify-between gap-3">
            <div>
              <h2>Hangi soru zor geldi?</h2>
              <p className="text-sm text-stone-500">
                {isMc ? "Her sorunun doğru cevaplanma oranı" : "Her sorudan alınan ortalama puanın soru puanına oranı"}
                {" "}· <span style={{ color: LOW }}>■</span> %40'ın altı
              </p>
            </div>
            {r!.booklets.length > 1 && (
              <div className="no-print flex gap-1">
                {r!.booklets.map((b) => (
                  <button key={b.booklet} onClick={() => setBooklet(b.booklet)}
                    className={`btn-sm btn ${bk.booklet === b.booklet ? "bg-brand-dark text-white" : "border border-stone-300 bg-white"}`}>
                    {b.booklet} kitapçığı ({b.studentCount})
                  </button>
                ))}
              </div>
            )}
          </div>

          {hardest.length > 0 && (
            <p className="mt-3 text-sm">
              En zor sorular:{" "}
              {hardest.map((q, i) => (
                <span key={q.questionNo}>
                  {i > 0 && ", "}
                  <b>{q.questionNo}. soru</b> (%{fmt(q.correctRate, 1)})
                </span>
              ))}
            </p>
          )}

          <div className="mt-4 h-64">
            <ResponsiveContainer width="100%" height="100%">
              <BarChart data={bk.questions} margin={{ top: 8, right: 8, left: -16, bottom: 0 }}>
                <CartesianGrid vertical={false} stroke={GRID} />
                <XAxis dataKey="questionNo" tick={{ fontSize: 11, fill: "#57534e" }} axisLine={{ stroke: GRID }} tickLine={false} interval={0} />
                <YAxis domain={[0, 100]} tickFormatter={(v) => `%${v}`} tick={{ fontSize: 12, fill: "#57534e" }} axisLine={false} tickLine={false} />
                <ReTooltip cursor={{ fill: "rgba(249,199,28,0.15)" }} content={<QuestionTip mc={isMc} />} />
                <Bar dataKey="correctRate" radius={[4, 4, 0, 0]} maxBarSize={28} animationDuration={400}>
                  {bk.questions.map((q) => <Cell key={q.questionNo} fill={q.correctRate < 40 ? LOW : INK} />)}
                </Bar>
              </BarChart>
            </ResponsiveContainer>
          </div>

          {/* Çeldirici analizi */}
          {isMc && (
            <>
              <h3 className="mt-6 font-semibold text-brand-dark">Öğrenciler hangi şıkka yöneldi?</h3>
              <p className="text-sm text-stone-500">Doğru şık yeşil; en çok seçilen yanlış şık turuncu. Bir soruda yanlış şık doğru şıktan çok seçildiyse soruyu kontrol etmek faydalı olabilir.</p>
              <div className="mt-3 overflow-x-auto rounded-lg border border-stone-200">
                <table className="table">
                  <thead>
                    <tr>
                      <th>Soru</th>
                      <th>Doğru</th>
                      <th className="text-right">Doğru %</th>
                      {CHOICES.map((c) => <th key={c} className="text-center">{c}</th>)}
                    </tr>
                  </thead>
                  <tbody>
                    {bk.questions.map((q) => <DistractorRow key={q.questionNo} q={q} />)}
                  </tbody>
                </table>
              </div>
            </>
          )}
        </section>
      )}

      {/* Öğrenme çıktıları */}
      {r!.outcomes.length > 0 && (
        <section className="card p-5">
          <h2>Öğrenme çıktısı başarısı</h2>
          <p className="text-sm text-stone-500">Her çıktıyı ölçen soruların ortalama başarı oranı (AMÜDEK raporları için){r!.booklets.length > 1 && " · soru numaraları A kitapçığına göre"}</p>
          <div className="mt-4 space-y-3">
            {r!.outcomes.map((o) => (
              <div key={o.code} className="grid grid-cols-[4rem_minmax(0,1fr)_4rem] items-center gap-3">
                <span className="badge justify-center bg-brand-dark text-white">{o.code}</span>
                <div>
                  <div className="text-sm">{o.description}</div>
                  <div className="mt-1 h-2.5 rounded-full bg-stone-100">
                    <div className="h-2.5 rounded-full" style={{ width: `${Math.min(100, o.successRate)}%`, background: o.successRate < 40 ? LOW : INK }} />
                  </div>
                  <div className="mt-0.5 text-xs text-stone-500">Sorular: {o.questions.join(", ")}</div>
                </div>
                <span className="text-right font-semibold tabular-nums">%{fmt(o.successRate, 1)}</span>
              </div>
            ))}
          </div>
        </section>
      )}

      {/* Öğrenci detayı */}
      <section className="card p-5">
        <h2>Öğrenci bazında inceleme</h2>
        <select className="no-print input mt-3 max-w-md" value={studentNo} onChange={(ev) => setStudentNo(ev.target.value)}>
          <option value="">Öğrenci seçin…</option>
          {r!.students.map((x) => (
            <option key={x.studentNo} value={x.studentNo}>
              {x.studentNo} · {x.fullName} — {x.absent ? "Girmedi" : fmt(x.finalScore)}
            </option>
          ))}
        </select>

        {student && (
          <div className="mt-4">
            <div className="flex flex-wrap gap-4 text-sm">
              <span><b>{student.fullName}</b> ({student.studentNo})</span>
              {student.booklet && <span>Kitapçık: <b>{student.booklet}</b></span>}
              {isMc && !student.absent && <span>D/Y/B: <b>{student.correct} / {student.wrong} / {student.blank}</b></span>}
              <span>Not: <b>{student.absent ? "Girmedi" : fmt(student.finalScore)}</b></span>
            </div>
            {student.answers.length > 0 && (
              <div className="mt-3 grid grid-cols-4 gap-2 sm:grid-cols-6 md:grid-cols-8 lg:grid-cols-10">
                {student.answers.map((a) => {
                  const ok = a.status === "Doğru" || a.status === "Tam";
                  const blank = a.status === "Boş" || a.status === "Sıfır";
                  return (
                    <div key={a.questionNo} title={a.status}
                      className={`rounded-lg border px-2 py-1.5 text-center text-sm ${
                        ok ? "border-emerald-200 bg-emerald-50" : blank ? "border-stone-200 bg-stone-50" : "border-orange-200 bg-orange-50"
                      }`}>
                      <div className="text-xs text-stone-500">{a.questionNo}. soru</div>
                      {isMc ? (
                        <div className="font-mono font-semibold">
                          {a.given || "—"} <span className="text-xs font-normal text-stone-500">/ {a.correct}</span>
                        </div>
                      ) : (
                        <div className="font-semibold tabular-nums">{fmt(a.score)} <span className="text-xs font-normal text-stone-500">/ {fmt(a.maxPoints)}</span></div>
                      )}
                    </div>
                  );
                })}
              </div>
            )}
          </div>
        )}
      </section>
    </div>
  );
}

function DistractorRow({ q }: { q: QuestionStat }) {
  const correct = q.correctAnswer;
  const wrongOnly = CHOICES.slice(0, 5).filter((c) => !correct.includes(c) && correct !== "Tümü");
  const topWrong = wrongOnly.reduce<string | null>((best, c) => ((q.choices[c] ?? 0) > (best ? q.choices[best] ?? 0 : 0) ? c : best), null);
  const suspicious = topWrong !== null && Math.max(...correct.split("").map((c) => q.choices[c] ?? 0)) < (q.choices[topWrong] ?? 0);
  return (
    <tr className={suspicious ? "bg-orange-50/60" : ""}>
      <td className="font-medium">{q.questionNo}{suspicious && <span title="Yanlış bir şık doğru şıktan daha çok seçildi"> ⚠</span>}</td>
      <td className="font-mono">{correct}</td>
      <td className="text-right tabular-nums">%{fmt(q.correctRate, 1)}</td>
      {CHOICES.map((c) => {
        const n = q.choices[c] ?? 0;
        const isCorrect = correct === "Tümü" ? false : correct.includes(c) && c.length === 1;
        const isTop = c === topWrong && n > 0;
        return (
          <td key={c} className={`text-center tabular-nums ${isCorrect ? "font-semibold text-emerald-700" : isTop ? "font-semibold text-orange-700" : n === 0 ? "text-stone-300" : ""}`}>
            {n}
          </td>
        );
      })}
    </tr>
  );
}

function QuestionTip({ active, payload, mc }: { active?: boolean; payload?: { payload: QuestionStat }[]; mc: boolean }) {
  if (!active || !payload?.length) return null;
  const q = payload[0].payload;
  return (
    <div className="rounded-lg border border-stone-200 bg-white px-3 py-2 text-sm shadow-lg">
      <div className="font-semibold">{q.questionNo}. soru</div>
      {mc ? (
        <>
          <div>Doğru cevap: <b>{q.correctAnswer}</b></div>
          <div>Doğru oranı: <b>%{fmt(q.correctRate, 1)}</b></div>
        </>
      ) : (
        <>
          <div>Ortalama: <b>{fmt(q.averageScore)}</b> / {fmt(q.maxPoints)}</div>
          <div>Başarı: <b>%{fmt(q.correctRate, 1)}</b></div>
        </>
      )}
    </div>
  );
}
