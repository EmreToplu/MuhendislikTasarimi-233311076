// [RAPOR2] Bölüm raporu bölümü (DepartmentPage): dönem bazında ders özetleri, bölüm toplamları ve indirme menüsü.
import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api/client";
import type { DepartmentReport } from "../api/rapor2Types";
import { ErrorText, Spinner } from "./ui";
import { FormatMenu } from "./FormatMenu";
import { OrgCoursesTable, OrgTotalsTiles, SemesterSelect, TermAccordion, groupByTerm, orgTotals, pct } from "./OrgReportParts";
import { fmt, semesterLabel } from "../lib/labels";

/** deptId: dekanlık için seçili bölüm; bölüm başkanında null (sunucu kendi bölümünü kullanır). year: "all" ya da "2026-2027". */
export default function DepartmentReportSection({ deptId, year }: { deptId: number | null; year: string }) {
  const [semester, setSemester] = useState("");
  const qs = (extra: Record<string, string> = {}) =>
    new URLSearchParams({ ...(deptId ? { departmentId: String(deptId) } : {}), year, ...(semester ? { semester } : {}), ...extra }).toString();

  const q = useQuery({
    queryKey: ["dept-report", deptId, year, semester],
    queryFn: () => api.get<DepartmentReport>(`/department/report?${qs()}`),
    staleTime: 0,
  });
  const r = q.data;
  const fileBase = r ? `${r.departmentName.replace(/[^A-Za-z0-9]+/g, "_")}_${year === "all" ? "Tum_yillar" : year}_${semester || "Tum_donemler"}_Bolum_Raporu` : "Bolum_Raporu";

  return (
    <section className="mt-8 space-y-4">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <h2>Bölüm raporu</h2>
          <p className="text-xs text-stone-500">
            {r ? <>{r.departmentName} · {r.year === "all" ? "Tüm yıllar" : r.year} · {r.semester ? semesterLabel[r.semester] : "Tüm dönemler"} · Rapor tarihi {new Date(r.reportDate).toLocaleDateString("tr-TR")}</> : "Dersler dönem bazında özetlenir."}
          </p>
        </div>
        <div className="flex flex-wrap gap-2">
          <SemesterSelect value={semester} onChange={setSemester} />
          <FormatMenu label="Bölüm raporunu indir" urlFor={(ext) => `/department/report.${ext}?${qs()}`} fileBase={fileBase} disabled={!r} />
        </div>
      </div>
      {q.isLoading ? <Spinner /> : q.error ? <ErrorText error={q.error} /> : r && (
        <>
          <OrgTotalsTiles t={r.totals} />
          {/* 14.12.2026: her dönem bir satır; tıklanınca o dönemin dersleri ve dönem toplamı açılır */}
          <TermAccordion groups={groupByTerm(r.courses, (c) => c.academicYear, (c) => c.semester)} emptyText="Seçilen yıl ve dönemde ders yok."
            summary={(g) => { const t = orgTotals(g.items); return <>
              <span>{t.courseCount} ders</span>
              <span>{t.students} öğrenci</span>
              <span>Ortalama {fmt(t.average)}</span>
              <span>Geçme {pct(t.passRate)}</span>
              {t.belowThreshold > 0 && <span className="text-red-600">{t.belowThreshold} çıktı hedefin altında</span>}
            </>; }}>
            {(g) => <OrgCoursesTable rows={g.items} totals={orgTotals(g.items)} totalLabel={`${g.year} ${semesterLabel[g.semester]} toplamı`} hideTerm />}
          </TermAccordion>
          <p className="text-xs text-stone-500">
            <b>Bölüm başkanlığına gönderilmemiş (Taslak) sınav raporları bu rapora katılmaz.</b>{" "}
            Ortalama ve geçme oranı, dönem değerlendirmesi açılmış derslerin harf notu verilen öğrencilerinden hesaplanır (kesinleşmiş derslerde kayıtlı değerler).
            <b> Öğrenme çıktılarına ulaşma:</b> öğrencilerin, bir öğrenme çıktısıyla eşleştirilen sorulardan aldığı puanın bu soruların toplam puanına oranı (çıktıların ortalaması).
            <b> Hedefe ulaşmayan çıktı:</b> bu oranı dersin başarı hedefinin altında kalan öğrenme çıktısı sayısıdır; kalan öğrenci sayısı değildir.
          </p>
        </>
      )}
    </section>
  );
}
