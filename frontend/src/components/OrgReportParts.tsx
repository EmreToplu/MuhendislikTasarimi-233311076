// [RAPOR2] Bölüm ve fakülte raporunda ortak parçalar: toplam kutuları ve ders özet tablosu.
import { Link } from "react-router-dom";
import type { OrgCourseRow, OrgTotals } from "../api/rapor2Types";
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

export function OrgCoursesTable({ rows, totals, totalLabel }: { rows: OrgCourseRow[]; totals: OrgTotals; totalLabel: string }) {
  const head = useAuth().user?.role === "DepartmentHead";   // [ROLLER] bölüm başkanı ders sayfasını açamaz: ad bağlantısız
  return (
    <div className="card overflow-x-auto p-0">
      <table className="table">
        <thead>
          <tr>
            <th>Ders</th>
            <th>Dönem</th>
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
                <div className="font-mono text-xs text-stone-500">{c.code}</div>
              </td>
              <td className="whitespace-nowrap text-xs">{c.academicYear}<br />{semesterLabel[c.semester]}{c.termFinalized && <span className="ml-1 text-sky-700">· kesinleşti</span>}</td>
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
          {rows.length === 0 && <tr><td colSpan={10} className="py-8 text-center text-stone-500">Seçilen yıl ve dönemde ders yok.</td></tr>}
        </tbody>
        {rows.length > 0 && (
          <tfoot>
            <tr className="border-t-2 border-stone-300 bg-stone-50 font-semibold">
              <td colSpan={3}>{totalLabel}</td>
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
