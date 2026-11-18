// [RAPOR2] Dekanlık: Fakülte raporu sekmesi — bölümlerin ve derslerin dönem bazında özeti, toplamlar, PDF/Word/Excel indirme.
import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { FacultyReport } from "../../api/rapor2Types";
import { ErrorText, Spinner } from "../../components/ui";
import { FormatMenu } from "../../components/FormatMenu";
import { OrgCoursesTable, OrgTotalsTiles, SemesterSelect, pct } from "../../components/OrgReportParts";
import { currentAcademicYear, fmt, semesterLabel } from "../../lib/labels";

function yearOptions(): string[] {
  const start = Number(currentAcademicYear().slice(0, 4));
  return Array.from({ length: 8 }, (_, i) => `${start + 1 - i}-${start + 2 - i}`);
}

export default function FacultyReportTab() {
  const [year, setYear] = useState(currentAcademicYear());
  const [semester, setSemester] = useState("");
  const qs = () => new URLSearchParams({ year, ...(semester ? { semester } : {}) }).toString();

  const q = useQuery({
    queryKey: ["faculty-report", year, semester],
    queryFn: () => api.get<FacultyReport>(`/faculty/report?${qs()}`),
    staleTime: 0,
  });
  const r = q.data;
  const fileBase = `Fakulte_${year === "all" ? "Tum_yillar" : year}_${semester || "Tum_donemler"}_Fakulte_Raporu`;

  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <h2>Fakülte raporu</h2>
          <p className="text-xs text-stone-500">
            {r ? <>{r.facultyName} · {r.year === "all" ? "Tüm yıllar" : r.year} · {r.semester ? semesterLabel[r.semester] : "Tüm dönemler"} · Rapor tarihi {new Date(r.reportDate).toLocaleDateString("tr-TR")}</> : "Bölümlerin ve derslerin dönem bazında özeti."}
          </p>
        </div>
        <div className="flex flex-wrap gap-2">
          <select className="input w-auto" value={year} onChange={(e) => setYear(e.target.value)} aria-label="Akademik yıl">
            <option value="all">Tüm yıllar</option>
            {yearOptions().map((y) => <option key={y} value={y}>{y} Akademik Yılı</option>)}
          </select>
          <SemesterSelect value={semester} onChange={setSemester} />
          <FormatMenu label="Fakülte raporunu indir" urlFor={(ext) => `/faculty/report.${ext}?${qs()}`} fileBase={fileBase} disabled={!r} />
        </div>
      </div>

      {q.isLoading ? <Spinner /> : q.error ? <ErrorText error={q.error} /> : r && (
        <>
          <OrgTotalsTiles t={r.totals} />

          <div className="card overflow-x-auto p-0">
            <table className="table">
              <thead>
                <tr>
                  <th>Bölüm</th><th>Bölüm başkanı</th><th className="text-right">Ders</th><th className="text-right">Tüm sınavı tamam</th>
                  <th className="text-right">Öğrenci</th><th className="text-right">Ortalama</th><th className="text-right">Geçme oranı</th>
                  <th className="text-right">Çıktı başarısı ort.</th><th className="text-right">Eşik altı çıktı</th><th className="text-right">İyileştirme önlemi</th>
                </tr>
              </thead>
              <tbody>
                {r.departments.map((d) => (
                  <tr key={d.departmentId}>
                    <td className="font-medium">{d.departmentName}</td>
                    <td className="text-xs">{d.headName ?? <span className="text-stone-400">Atanmadı</span>}</td>
                    <td className="text-right tabular-nums">{d.totals.courseCount}</td>
                    <td className="text-right tabular-nums">{d.totals.completedCourseCount}</td>
                    <td className="text-right tabular-nums">{d.totals.students}</td>
                    <td className="text-right tabular-nums">{fmt(d.totals.average)}</td>
                    <td className="text-right tabular-nums">{pct(d.totals.passRate)}</td>
                    <td className="text-right tabular-nums">{pct(d.totals.outcomeAverage)}</td>
                    <td className={`text-right tabular-nums ${d.totals.belowThreshold > 0 ? "font-medium text-red-600" : ""}`}>{d.totals.belowThreshold}</td>
                    <td className="text-right tabular-nums">{d.totals.improvements}</td>
                  </tr>
                ))}
                {r.departments.length === 0 && <tr><td colSpan={10} className="py-8 text-center text-stone-500">Fakültede tanımlı bölüm yok.</td></tr>}
              </tbody>
            </table>
          </div>

          {r.departments.filter((d) => d.courses.length > 0).map((d) => (
            <div key={d.departmentId} className="space-y-2">
              <h3 className="text-sm font-semibold text-stone-800">{d.departmentName}</h3>
              <OrgCoursesTable rows={d.courses} totals={d.totals} totalLabel="Bölüm toplamı" />
            </div>
          ))}
          <p className="text-xs text-stone-500">
            Ortalama ve geçme oranı, dönem değerlendirmesi açılmış derslerin harf notu verilen öğrencilerinden hesaplanır; toplam ortalama öğrenci sayısıyla ağırlıklıdır.
            Çıktı başarısı: dersin tamamlanmış sınavlarındaki çıktıların puan ağırlıklı birleşimi; eşik altı: ders eşiğinin altında kalan çıktı sayısı.
          </p>
        </>
      )}
    </div>
  );
}
