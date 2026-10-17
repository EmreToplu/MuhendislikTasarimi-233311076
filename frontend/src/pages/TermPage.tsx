import { useState } from "react";
import { Link, useParams } from "react-router-dom";
import { useQuery } from "@tanstack/react-query";
import { api, download } from "../api/client";
import type { Course, TermData } from "../api/types";
import { Alert, ErrorText, PageHeader, Spinner, StatTile, Tooltip } from "../components/ui";
import { fmt, letterTooltip } from "../lib/labels";

const failing = new Set(["FF", "FD"]);

/** Dönem Değerlendirme: vize + final/bütünleme → dönem puanı → harf notu. */
export default function TermPage() {
  const { courseId } = useParams();
  const course = useQuery({ queryKey: ["course", courseId], queryFn: () => api.get<Course>(`/courses/${courseId}`) });
  const term = useQuery({ queryKey: ["term", courseId], queryFn: () => api.get<TermData>(`/courses/${courseId}/term`), staleTime: 0 });
  const [filter, setFilter] = useState("");
  const [dlError, setDlError] = useState<unknown>(null);

  if (term.isLoading || course.isLoading) return <Spinner />;
  if (term.error || course.error) return <ErrorText error={term.error || course.error} />;
  const t = term.data!;
  const c = course.data!;

  if (!t.available) {
    return (
      <div>
        <Link to={`/ders/${c.id}`} className="text-sm text-stone-500 hover:underline">← {c.code} · {c.name}</Link>
        <PageHeader title="Dönem Değerlendirme" />
        <Alert kind="info">{t.reason}</Alert>
      </div>
    );
  }

  const scored = t.rows.filter((r) => r.termScore !== null);
  const avg = scored.length ? scored.reduce((s, r) => s + (r.termScore ?? 0), 0) / scored.length : 0;
  const passed = scored.filter((r) => r.letter && !failing.has(r.letter)).length;
  const visible = t.rows.filter((r) => !filter || r.studentNo.includes(filter) || r.fullName.toLocaleLowerCase("tr").includes(filter.toLocaleLowerCase("tr")));

  const cell = (v: number | null, absent: boolean) => (absent ? <span className="text-stone-400">G</span> : v === null ? <span className="text-stone-300">—</span> : fmt(v));

  const excel = async () => {
    setDlError(null);
    try {
      await download(`/courses/${c.id}/term.xlsx`, `${c.code}_${c.academicYear}_Donem_Notlari.xlsx`);
    } catch (e) {
      setDlError(e);
    }
  };

  return (
    <div className="space-y-6">
      <div>
        <Link to={`/ders/${c.id}`} className="text-sm text-stone-500 hover:underline">← {c.code} · {c.name}</Link>
        <PageHeader
          title="Dönem Değerlendirme"
          subtitle={`${c.code} · ${c.name} · ${c.academicYear}`}
          actions={
            <>
              <button className="btn-outline" onClick={() => window.print()}>🖨 Yazdır</button>
              <button className="btn-primary" onClick={excel}>⬇ Excel indir</button>
            </>
          }
        />
        <ErrorText error={dlError} />
      </div>

      <div className="grid grid-cols-2 gap-3 md:grid-cols-4">
        <StatTile label="Öğrenci" value={t.rows.length} />
        <StatTile label="Dönem ortalaması" value={fmt(avg)} />
        <StatTile label="Geçen" value={passed} hint={scored.length ? `%${fmt((passed / scored.length) * 100, 0)}` : undefined} />
        <StatTile label="Ağırlıklar" value={<span className="text-lg">Vize %{fmt(t.midtermWeight)} · Final %{fmt(t.finalWeight)}</span>}
          hint={t.makeupRule === "MakeupReplacesFinal" ? "Bütünleme esas alınır" : "Final/bütünlemeden yüksek olan alınır"} />
      </div>

      {/* Harf dağılımı: açıklamalar fareyle üzerine gelince görünür */}
      <section className="card p-5">
        <h2>Harf notu dağılımı</h2>
        <div className="mt-3 flex flex-wrap gap-2">
          {t.letterCounts.map((l) => (
            <Tooltip key={l.letter} text={letterTooltip(l.letter, t.ranges)}>
              <span className={`rounded-lg border px-3 py-2 text-center ${failing.has(l.letter) ? "border-orange-200 bg-orange-50" : "border-stone-200 bg-white"}`}>
                <span className="block font-mono text-lg font-semibold text-brand-dark">{l.letter}</span>
                <span className="block text-xs text-stone-500">{l.count} öğrenci</span>
              </span>
            </Tooltip>
          ))}
        </div>
      </section>

      <section className="card p-5">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h2>Öğrenci notları</h2>
          <input className="input no-print max-w-xs" placeholder="Öğrenci no veya ad ara…" value={filter} onChange={(e) => setFilter(e.target.value)} />
        </div>
        <div className="mt-3 overflow-x-auto rounded-lg border border-stone-200">
          <table className="table">
            <thead>
              <tr>
                <th>Öğrenci No</th>
                <th>Ad Soyad</th>
                <th className="text-right">Vize (Puan)</th>
                <th className="text-right">Final (Puan)</th>
                {t.hasMakeup && <th className="text-right">Bütünleme (Puan)</th>}
                <th className="text-right">Dönem Puanı</th>
                <th className="text-center">Final (Harf)</th>
              </tr>
            </thead>
            <tbody>
              {visible.map((r) => (
                <tr key={r.studentNo}>
                  <td className="font-mono">{r.studentNo}</td>
                  <td>{r.fullName}</td>
                  <td className="text-right tabular-nums">{cell(r.midterm, r.midtermAbsent)}</td>
                  <td className={`text-right tabular-nums ${r.usedMakeup ? "text-stone-400 line-through" : ""}`}>{cell(r.final, r.finalAbsent)}</td>
                  {t.hasMakeup && (
                    <td className="text-right tabular-nums">
                      {cell(r.makeup, r.makeupAbsent)}
                      {r.usedMakeup && <span className="ml-1 text-xs text-brand-goldDark" title="Finalin yerine geçti">★</span>}
                    </td>
                  )}
                  <td className="text-right font-semibold tabular-nums">{r.termScore ?? "—"}</td>
                  <td className="text-center">
                    {r.letter ? (
                      <Tooltip text={letterTooltip(r.letter, t.ranges)}>
                        <span className={`badge font-mono text-sm ${failing.has(r.letter) ? "bg-orange-100 text-orange-800" : "bg-brand-goldSoft text-brand-dark"}`}>
                          {r.letter}
                        </span>
                      </Tooltip>
                    ) : <span className="text-stone-300">—</span>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        {t.hasMakeup && <p className="mt-2 text-xs text-stone-500">★ Bütünleme notu finalin yerine geçti (aynı ağırlıkla). G = sınava girmedi.</p>}
      </section>
    </div>
  );
}
