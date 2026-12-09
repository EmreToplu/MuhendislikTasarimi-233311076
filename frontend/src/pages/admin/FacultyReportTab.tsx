// [RAPOR2] Dekanlık: Raporlar — fakülte raporu ile bölüm raporları tek sayfada (kullanıcı 3 taslaktan A'yı, akordeonu seçti).
// Üstte yıl/dönem ve fakülte raporu indirme, fakülte toplamları; altında her bölüm kapalı bir satır (özet sayılar + bölüm raporunu indir).
// Satıra tıklayınca o bölümün ders tablosu açılır. Veriler tek istekte gelir (GET faculty/report).
import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { FacultyReport } from "../../api/rapor2Types";
import { ErrorText, Spinner } from "../../components/ui";
import { FormatMenu } from "../../components/FormatMenu";
import { OrgCoursesTable, OrgTotalsTiles, SemesterSelect, pct } from "../../components/OrgReportParts";
import type { FacultyDepartment } from "../../api/rapor2Types";
import { currentAcademicYear, fmt, semesterLabel } from "../../lib/labels";

function yearOptions(): string[] {
  const start = Number(currentAcademicYear().slice(0, 4));
  return Array.from({ length: 8 }, (_, i) => `${start + 1 - i}-${start + 2 - i}`);
}

export default function FacultyReportTab() {
  const [year, setYear] = useState(currentAcademicYear());
  const [semester, setSemester] = useState("");
  const [open, setOpen] = useState<Set<number>>(new Set());   // açık bölümler; başta hepsi kapalı
  const params = (extra: Record<string, string> = {}) => new URLSearchParams({ year, ...(semester ? { semester } : {}), ...extra }).toString();

  const q = useQuery({
    queryKey: ["faculty-report", year, semester],
    queryFn: () => api.get<FacultyReport>(`/faculty/report?${params()}`),
    staleTime: 0,
  });
  const r = q.data;
  const period = `${year === "all" ? "Tum_yillar" : year}_${semester || "Tum_donemler"}`;
  const toggle = (id: number) => setOpen((p) => { const n = new Set(p); if (n.has(id)) n.delete(id); else n.add(id); return n; });
  const allOpen = !!r && r.departments.length > 0 && r.departments.every((d) => open.has(d.departmentId));

  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <p className="text-xs text-stone-500">
          {r ? <>{r.facultyName} · {r.year === "all" ? "Tüm yıllar" : r.year} · {r.semester ? semesterLabel[r.semester] : "Tüm dönemler"} · Rapor tarihi {new Date(r.reportDate).toLocaleDateString("tr-TR")}</> : "Fakültenin ve bölümlerin dönem bazında özeti."}
        </p>
        <div data-tour="rapor-filtre" className="flex flex-wrap gap-2">
          <select className="input w-auto" value={year} onChange={(e) => setYear(e.target.value)} aria-label="Akademik yıl">
            <option value="all">Tüm yıllar</option>
            {yearOptions().map((y) => <option key={y} value={y}>{y} Akademik Yılı</option>)}
          </select>
          <SemesterSelect value={semester} onChange={setSemester} />
          <FormatMenu label="Fakülte raporunu indir" urlFor={(ext) => `/faculty/report.${ext}?${params()}`} fileBase={`Fakulte_${period}_Fakulte_Raporu`} disabled={!r} />
        </div>
      </div>

      {q.isLoading ? <Spinner /> : q.error ? <ErrorText error={q.error} /> : r && (
        <>
          <div data-tour="rapor-ozet"><OrgTotalsTiles t={r.totals} /></div>

          <div data-tour="rapor-bolumler" className="space-y-2">
            <div className="flex items-center justify-between px-1">
              <h3 className="text-sm font-semibold text-stone-800">Bölümler <span className="font-normal text-stone-500">({r.departments.length})</span></h3>
              {r.departments.length > 0 && (
                <button className="text-sm font-medium text-orange-700 hover:underline"
                  onClick={() => setOpen(allOpen ? new Set() : new Set(r.departments.map((d) => d.departmentId)))}>
                  {allOpen ? "Hepsini kapat" : "Hepsini aç"}
                </button>
              )}
            </div>
            {r.departments.length > 0 && (
              <div className="hidden grid-cols-[1fr_repeat(4,5.5rem)_7.5rem_9.5rem] gap-2 px-4 text-xs text-stone-500 md:grid">
                <span>Bölüm</span><span className="text-right">Ders</span><span className="text-right">Öğrenci</span><span className="text-right">Ortalama</span>
                <span className="text-right">Geçme</span><span className="text-right" title="Ulaşma oranı dersin başarı hedefinin altında kalan öğrenme çıktısı sayısı">Hedefe ulaşmayan çıktı</span><span />
              </div>
            )}
            {r.departments.map((d) => (
              <DepartmentRow key={d.departmentId} d={d} open={open.has(d.departmentId)} onToggle={() => toggle(d.departmentId)}
                urlFor={(ext) => `/department/report.${ext}?${params({ departmentId: String(d.departmentId) })}`}
                fileBase={`${d.departmentName.replace(/[^A-Za-z0-9]+/g, "_")}_${period}_Bolum_Raporu`} />
            ))}
            {r.departments.length === 0 && <p className="card py-8 text-center text-sm text-stone-500">Fakültede tanımlı bölüm yok.</p>}
          </div>

          <p className="text-xs text-stone-500">
            Ortalama ve geçme oranı, dönem değerlendirmesi açılmış derslerin harf notu verilen öğrencilerinden hesaplanır; toplam ortalama öğrenci sayısıyla ağırlıklıdır.
            <b> Öğrenme çıktılarına ulaşma:</b> öğrencilerin, bir öğrenme çıktısıyla eşleştirilen sorulardan aldığı puanın bu soruların toplam puanına oranı (çıktıların ortalaması).
            <b> Hedefe ulaşmayan çıktı:</b> bu oranı dersin başarı hedefinin altında kalan öğrenme çıktısı sayısıdır; kalan öğrenci sayısı değildir.
          </p>
        </>
      )}
    </div>
  );
}

/** Bölüm satırı: kapalıyken özet sayılar; tıklayınca dersler tablosu açılır. İndirme düğmesi satırı açıp kapatmaz. */
function DepartmentRow({ d, open, onToggle, urlFor, fileBase }: {
  d: FacultyDepartment; open: boolean; onToggle: () => void; urlFor: (ext: string) => string; fileBase: string;
}) {
  const t = d.totals;
  return (
    <div className={`card p-0 ${open ? "ring-1 ring-orange-200" : ""}`}>
      <div role="button" tabIndex={0} aria-expanded={open} onClick={onToggle}
        onKeyDown={(e) => { if (e.key === "Enter" || e.key === " ") { e.preventDefault(); onToggle(); } }}
        className={`grid cursor-pointer select-none grid-cols-[1fr_auto] items-center gap-2 px-4 py-3 md:grid-cols-[1fr_repeat(4,5.5rem)_7.5rem_9.5rem] ${open ? "rounded-t-2xl bg-orange-50" : "rounded-2xl hover:bg-stone-50"}`}>
        <div className="flex min-w-0 items-center gap-2">
          <svg viewBox="0 0 20 20" fill="currentColor" className={`h-4 w-4 shrink-0 text-stone-400 transition-transform ${open ? "rotate-90 text-orange-500" : ""}`}>
            <path fillRule="evenodd" d="M7.2 4.2a.75.75 0 0 1 1.06 0l5.25 5.25a.75.75 0 0 1 0 1.06L8.26 15.8a.75.75 0 1 1-1.06-1.06L11.94 10 7.2 5.26a.75.75 0 0 1 0-1.06z" clipRule="evenodd" />
          </svg>
          <div className="min-w-0">
            <div className={`truncate font-medium ${open ? "text-orange-800" : "text-stone-900"}`}>{d.departmentName}</div>
            <div className="truncate text-xs text-stone-500">{d.headName ? `Bölüm başkanı: ${d.headName}` : "Bölüm başkanı atanmadı"}</div>
          </div>
        </div>
        <span className="hidden text-right tabular-nums md:block">{t.courseCount}</span>
        <span className="hidden text-right tabular-nums md:block">{t.students}</span>
        <span className="hidden text-right tabular-nums md:block">{fmt(t.average)}</span>
        <span className="hidden text-right tabular-nums md:block">{pct(t.passRate)}</span>
        <span className={`hidden text-right tabular-nums md:block ${t.belowThreshold > 0 ? "font-medium text-red-600" : ""}`}>{t.belowThreshold}</span>
        <div className="flex justify-end" onClick={(e) => e.stopPropagation()} onKeyDown={(e) => e.stopPropagation()}>
          <FormatMenu label="Bölüm raporu" className="btn-outline btn-sm" urlFor={urlFor} fileBase={fileBase} />
        </div>
      </div>
      {open && (
        <div className="overflow-x-auto rounded-b-2xl border-t border-orange-100 p-3">
          {d.courses.length > 0
            ? <OrgCoursesTable rows={d.courses} totals={t} totalLabel="Bölüm toplamı" />
            : <p className="py-4 text-center text-sm text-stone-500">Bu dönemde bölümün dersi yok.</p>}
        </div>
      )}
    </div>
  );
}
