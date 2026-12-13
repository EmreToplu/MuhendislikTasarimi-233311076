// [RAPOR2] Bölüm ve fakülte raporunda ortak parçalar: toplam kutuları ve ders özet tablosu.
import { useState, type ReactNode } from "react";
import { Link } from "react-router-dom";
import type { OrgCourseRow, OrgTotals } from "../api/rapor2Types";
import type { Semester } from "../api/types";
import { fmt, semesterLabel } from "../lib/labels";
import { useAuth } from "../auth/AuthContext";
import { StatTile } from "./ui";

export const pct = (n: number | null | undefined, d = 1) => (n === null || n === undefined ? "—" : `%${fmt(n, d)}`);

export function OrgTotalsTiles({ t }: { t: OrgTotals }) {
  return (
    <div className="grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-5">
      <StatTile label="Ders" value={t.courseCount} hint={`${t.completedCourseCount} dersin tüm sınavları tamam`} />
      <StatTile label="Ortalama (dönem puanı)" value={fmt(t.average)} hint={`${t.students} öğrenci · öğrenci sayısıyla ağırlıklı`} />
      <StatTile label="Geçme oranı" value={pct(t.passRate)} />
      <StatTile label="Öğrenme çıktılarına ulaşma" value={pct(t.outcomeAverage)} hint={`${t.belowThreshold} çıktı hedefin altında`} />
      <StatTile label="İyileştirme önlemi" value={t.improvements} />
    </div>
  );
}

/** hideTerm: satırlar tek bir dönemden (dönem başlığı altında); Dönem sütunu gösterilmez. */
export function OrgCoursesTable({ rows, totals, totalLabel, hideTerm = false }: { rows: OrgCourseRow[]; totals: OrgTotals; totalLabel: string; hideTerm?: boolean }) {
  const head = useAuth().user?.role === "DepartmentHead";   // [ROLLER] bölüm başkanı ders sayfasını açamaz: ad bağlantısız
  return (
    <div className="card overflow-x-auto p-0">
      <table className="table">
        <thead>
          <tr>
            <th>Ders</th>
            {!hideTerm && <th>Dönem</th>}
            <th>Öğretim elemanı</th>
            <th className="text-right">Sınav (tamam / toplam)</th>
            <th className="text-right">Öğrenci</th>
            <th className="text-right">Ortalama</th>
            <th className="text-right">Geçme oranı</th>
            <th className="text-right" title="Öğrencilerin, öğrenme çıktılarıyla eşleştirilen sorulardan aldığı puan oranı (çıktıların ortalaması)">Çıktılara ulaşma</th>
            <th className="text-right" title="Ulaşma oranı dersin başarı hedefinin altında kalan öğrenme çıktısı sayısı">Hedefe ulaşmayan çıktı</th>
            <th className="text-right">İyileştirme önlemi</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((c) => (
            <tr key={c.courseId}>
              <td>
                {head ? <span className="font-medium">{c.name}</span> : <Link to={`/ders/${c.courseId}`} className="font-medium hover:underline">{c.name}</Link>}
                <div className="font-mono text-xs text-stone-500">{c.code}{hideTerm && c.termFinalized && <span className="ml-1 font-sans text-sky-700">· kesinleşti</span>}</div>
              </td>
              {!hideTerm && <td className="whitespace-nowrap text-xs">{c.academicYear}<br />{semesterLabel[c.semester]}{c.termFinalized && <span className="ml-1 text-sky-700">· kesinleşti</span>}</td>}
              <td className="text-xs">{c.instructors || <span className="text-red-600">Atanmadı</span>}</td>
              <td className="text-right tabular-nums">
                <span className={c.examCount > 0 && c.completedExamCount >= c.examCount ? "text-emerald-700" : "text-amber-700"}>{c.completedExamCount} / {c.examCount}</span>
              </td>
              <td className="text-right tabular-nums">{c.termAvailable ? c.students : "—"}</td>
              <td className="text-right tabular-nums">{fmt(c.average)}</td>
              <td className="text-right tabular-nums">{pct(c.passRate)}</td>
              <td className="text-right tabular-nums">{c.measuredOutcomes === 0 ? "—" : pct(c.outcomeAverage)}</td>
              <td className={`text-right tabular-nums ${c.belowThreshold > 0 ? "font-medium text-red-600" : ""}`}>{c.measuredOutcomes === 0 ? "—" : c.belowThreshold}</td>
              <td className="text-right tabular-nums">{c.improvements}</td>
            </tr>
          ))}
          {rows.length === 0 && <tr><td colSpan={hideTerm ? 9 : 10} className="py-8 text-center text-stone-500">Seçilen yıl ve dönemde ders yok.</td></tr>}
        </tbody>
        {rows.length > 0 && (
          <tfoot>
            <tr className="border-t-2 border-stone-300 bg-stone-50 font-semibold">
              <td colSpan={hideTerm ? 2 : 3}>{totalLabel}</td>
              <td className="text-right tabular-nums">{totals.completedCourseCount} / {totals.courseCount} ders</td>
              <td className="text-right tabular-nums">{totals.students}</td>
              <td className="text-right tabular-nums">{fmt(totals.average)}</td>
              <td className="text-right tabular-nums">{pct(totals.passRate)}</td>
              <td className="text-right tabular-nums">{pct(totals.outcomeAverage)}</td>
              <td className="text-right tabular-nums">{totals.belowThreshold}</td>
              <td className="text-right tabular-nums">{totals.improvements}</td>
            </tr>
          </tfoot>
        )}
      </table>
    </div>
  );
}

export function SemesterSelect({ value, onChange }: { value: string; onChange: (v: string) => void }) {
  return (
    <select className="input w-auto" value={value} onChange={(e) => onChange(e.target.value)} aria-label="Dönem">
      <option value="">Tüm dönemler</option>
      <option value="Guz">Güz</option>
      <option value="Bahar">Bahar</option>
      <option value="Yaz">Yaz</option>
    </select>
  );
}

/** Sunucudaki Rapor2Logic.Totals ile aynı hesap (bir dönemin satırlarından toplam). */
export function orgTotals(rows: OrgCourseRow[]): OrgTotals {
  const graded = rows.reduce((n, c) => n + c.students, 0);
  const withAvg = rows.filter((c) => c.average !== null && c.students > 0);
  const avgN = withAvg.reduce((n, c) => n + c.students, 0);
  const oc = rows.filter((c) => c.outcomeAverage !== null).map((c) => c.outcomeAverage!);
  const round = (v: number, d: number) => Math.round(v * 10 ** d) / 10 ** d;
  return {
    courseCount: rows.length,
    completedCourseCount: rows.filter((c) => c.examCount > 0 && c.completedExamCount >= c.examCount).length,
    students: graded,
    average: avgN === 0 ? null : round(withAvg.reduce((n, c) => n + c.average! * c.students, 0) / avgN, 2),
    passRate: graded === 0 ? null : round((100 * rows.reduce((n, c) => n + c.passed, 0)) / graded, 1),
    outcomeAverage: oc.length === 0 ? null : round(oc.reduce((a, b) => a + b, 0) / oc.length, 1),
    belowThreshold: rows.reduce((n, c) => n + c.belowThreshold, 0),
    improvements: rows.reduce((n, c) => n + c.improvements, 0),
  };
}

// ------------------------------------------------------------------ 14.12.2026: dönem dönem açılır satırlar

export interface TermGroup<T> { key: string; year: string; semester: Semester; items: T[] }
const SEM_ORDER: Record<string, number> = { Guz: 0, Bahar: 1, Yaz: 2 };

/** Kayıtları akademik yıl + döneme göre gruplar; en yeni dönem en üstte. */
export function groupByTerm<T>(items: T[], year: (t: T) => string, semester: (t: T) => Semester): TermGroup<T>[] {
  const map = new Map<string, TermGroup<T>>();
  for (const it of items) {
    const y = year(it), s = semester(it), key = `${y}|${s}`;
    if (!map.has(key)) map.set(key, { key, year: y, semester: s, items: [] });
    map.get(key)!.items.push(it);
  }
  const order = (g: TermGroup<T>) => Number(g.year.slice(0, 4) || 0) * 10 + (SEM_ORDER[g.semester] ?? 9);
  return [...map.values()].sort((a, b) => order(b) - order(a));
}

/**
 * Açılır satır listesi: her grup bir satır, tıklanınca içeriği açılır (birden fazla açık kalabilir). Tek grup varsa açık gelir.
 * title: satırın adı; summary: sağdaki kısa özet; children: açılan içerik; noun: "Bütün dönemleri aç" düğmesindeki ad.
 */
export function Accordion<G extends { key: string }>({ groups, title, summary, children, emptyText, noun }: {
  groups: G[]; title: (g: G) => ReactNode; summary: (g: G) => ReactNode; children: (g: G) => ReactNode; emptyText: string; noun: string;
}) {
  const [open, setOpen] = useState<Set<string>>(new Set());
  const single = groups.length === 1;
  const isOpen = (k: string) => single || open.has(k);
  const flip = (k: string) => setOpen((p) => { const n = new Set(p); if (n.has(k)) n.delete(k); else n.add(k); return n; });
  const allOpen = groups.length > 0 && groups.every((g) => open.has(g.key));
  if (groups.length === 0) return <p className="card py-8 text-center text-sm text-stone-500">{emptyText}</p>;
  return (
    <div className="space-y-2">
      {groups.length > 1 && (
        <div className="flex justify-end">
          <button className="btn-outline btn-sm" onClick={() => setOpen(allOpen ? new Set() : new Set(groups.map((g) => g.key)))}>
            {allOpen ? `Bütün ${noun} kapat` : `Bütün ${noun} aç`}
          </button>
        </div>
      )}
      {groups.map((g) => {
        const on = isOpen(g.key);
        return (
          <div key={g.key} className={`card overflow-hidden p-0 ${on ? "ring-1 ring-orange-200" : ""}`}>
            <button type="button" aria-expanded={on} disabled={single} onClick={() => flip(g.key)}
              className={`flex w-full flex-wrap items-center gap-x-4 gap-y-1 px-4 py-3 text-left transition ${on ? "bg-orange-50" : "hover:bg-stone-50"} ${single ? "cursor-default" : ""}`}>
              {!single && <span aria-hidden className={`inline-block w-3 text-xs text-stone-400 transition-transform ${on ? "rotate-90" : ""}`}>▶</span>}
              <span className="font-semibold text-stone-900">{title(g)}</span>
              <span className="flex flex-1 flex-wrap items-center justify-end gap-x-3 gap-y-1 text-xs text-stone-500">{summary(g)}</span>
            </button>
            {on && <div className="space-y-4 border-t border-stone-100 p-4">{children(g)}</div>}
          </div>
        );
      })}
    </div>
  );
}

/** Her dönem bir satır (Accordion); en yeni dönem en üstte. */
export function TermAccordion<T>({ groups, summary, children, emptyText }: {
  groups: TermGroup<T>[]; summary: (g: TermGroup<T>) => ReactNode; children: (g: TermGroup<T>) => ReactNode; emptyText: string;
}) {
  return <Accordion groups={groups} noun="dönemleri" emptyText={emptyText} summary={summary} title={(g) => `${g.year} ${semesterLabel[g.semester]}`}>{children}</Accordion>;
}
