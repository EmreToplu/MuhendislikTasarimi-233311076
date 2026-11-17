import { useState } from "react";
import { Link } from "react-router-dom";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api/client";
import type { Course } from "../api/types";
import { CourseFormModal } from "../components/CourseFormModal";
import { ErrorText, PageHeader, Spinner } from "../components/ui";
import type { Semester } from "../api/types";
import { currentAcademicYear, examTypeLabel, semesterLabel } from "../lib/labels";

const SEMESTERS: Semester[] = ["Guz", "Bahar", "Yaz"];
const SEM_KEY = "sd_dashboard_semester";
const readSem = (): Semester | "all" => {
  try {
    const v = localStorage.getItem(SEM_KEY);
    return v === "Guz" || v === "Bahar" || v === "Yaz" ? v : "all";
  } catch {
    return "all";
  }
};

const ALL = "all";

/** Ders Panosu: seçilen akademik yıla (ya da tüm yıllara) ait dersler kart hâlinde. */
export default function DashboardPage() {
  const [year, setYear] = useState(currentAcademicYear());
  const allYears = year === ALL;
  const [newOpen, setNewOpen] = useState(false);
  // Dönem filtresi (Tümü / Güz / Bahar / Yaz); tarayıcıda hatırlanır
  const [sem, setSemState] = useState<Semester | "all">(readSem);
  const setSem = (v: Semester | "all") => {
    setSemState(v);
    try {
      localStorage.setItem(SEM_KEY, v);
    } catch {
      /* yoksay */
    }
  };

  const years = useQuery({ queryKey: ["years"], queryFn: () => api.get<string[]>("/courses/years") });
  const courses = useQuery({
    queryKey: ["courses", year],
    queryFn: () => api.get<Course[]>(`/courses?year=${encodeURIComponent(year)}`),
  });

  const filtered = (courses.data ?? [])
    .filter((c) => sem === "all" || c.semester === sem)
    .sort((a, b) => b.academicYear.localeCompare(a.academicYear)          // tüm yıllarda: yeni yıl önce
      || SEMESTERS.indexOf(a.semester) - SEMESTERS.indexOf(b.semester) || a.code.localeCompare(b.code));
  const yearText = allYears ? "Hiçbir akademik yılda" : `${year} akademik yılında`;

  return (
    <div>
      <PageHeader
        title="Ders Panosu"
        subtitle="Bir derse tıklayarak sınav girişine başlayın."
        actions={
          <>
            <select className="input w-auto" value={year} onChange={(e) => setYear(e.target.value)} aria-label="Akademik yıl">
              <option value={ALL}>Tüm yıllar</option>
              {(years.data ?? (allYears ? [] : [year])).map((y) => (
                <option key={y} value={y}>{y} Akademik Yılı</option>
              ))}
            </select>
            <button className="btn-gold" onClick={() => setNewOpen(true)}>+ Yeni Ders Ekle</button>
          </>
        }
      />

      {courses.data && courses.data.length > 0 && (
        <div className="mb-5 flex flex-wrap items-center gap-3">
          <span className="text-sm font-medium text-stone-600">Dönem</span>
          <div className="inline-flex rounded-lg border border-stone-200 bg-stone-50 p-0.5" role="tablist" aria-label="Dönem filtresi">
            {(["all", ...SEMESTERS] as const).map((s) => {
              const n = s === "all" ? courses.data!.length : courses.data!.filter((c) => c.semester === s).length;
              const active = sem === s;
              return (
                <button key={s} role="tab" aria-selected={active} onClick={() => setSem(s)}
                  className={`flex items-center gap-1.5 rounded-md px-3 py-1.5 text-sm transition ${
                    active ? "bg-white font-semibold text-stone-900 shadow-sm ring-1 ring-stone-200" : "text-stone-500 hover:text-stone-800"}`}>
                  {s === "all" ? "Tümü" : semesterLabel[s]}
                  <span className={`text-[11px] tabular-nums ${active ? "text-orange-600" : "text-stone-400"}`}>{n}</span>
                </button>
              );
            })}
          </div>
        </div>
      )}

      {courses.isLoading ? (
        <Spinner />
      ) : courses.error ? (
        <ErrorText error={courses.error} />
      ) : courses.data!.length === 0 ? (
        <div className="card flex flex-col items-center gap-3 px-6 py-16 text-center">
          <p className="text-stone-600">{yearText} henüz dersiniz yok.</p>
          <button className="btn-gold" onClick={() => setNewOpen(true)}>+ Yeni Ders Ekle</button>
        </div>
      ) : filtered.length === 0 ? (
        <div className="card flex flex-col items-center gap-3 px-6 py-12 text-center">
          <p className="text-stone-600">{allYears ? "Hiçbir yılın" : `${year} akademik yılının`} {sem !== "all" && semesterLabel[sem]} döneminde dersiniz yok.</p>
          <button className="btn-outline btn-sm" onClick={() => setSem("all")}>Tüm dönemleri göster</button>
        </div>
      ) : (
        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
          {filtered.map((c) => (
            <CourseCard key={c.id} course={c} />
          ))}
        </div>
      )}

      <CourseFormModal open={newOpen} onClose={() => setNewOpen(false)} year={allYears ? currentAcademicYear() : year}
        onSaved={(c) => {
          // yeni ders başka yıl/dönemdeyse panoda onu göster
          if (!allYears && c.academicYear !== year) setYear(c.academicYear);
          if (sem !== "all" && c.semester !== sem) setSem(c.semester);
        }} />
    </div>
  );
}

function CourseCard({ course }: { course: Course }) {
  const done = course.exams.filter((e) => e.isCompleted);
  return (
    <Link to={`/ders/${course.id}`} className="card group block overflow-hidden transition hover:-translate-y-0.5 hover:shadow-md">
      <div className="h-1.5 bg-brand-gold" />
      <div className="p-5">
        <div className="flex items-start justify-between gap-2">
          <span className="badge bg-orange-50 text-orange-700">{course.code}</span>
          <span className="text-right text-xs text-stone-500">
            <span className="font-medium text-stone-700">{course.academicYear}</span> · {semesterLabel[course.semester]} dönemi
          </span>
        </div>
        <h2 className="mt-3 group-hover:underline">{course.name}</h2>
        {/* [ROLLER] yardımcı olarak atanılan derslerde rozet */}
        {course.myRole === "Assistant" && (
          <span className="badge mt-2 bg-sky-50 text-sky-700 ring-1 ring-sky-200">Yardımcı olarak atandınız</span>
        )}
        {!course.isMine && <p className="mt-1 text-xs text-stone-500">Öğretim elemanı: {course.instructors.join(", ")}</p>}
        {course.myRole === "Assistant" && course.instructors.length > 0 && <p className="mt-1 text-xs text-stone-500">Sorumlu: {course.instructors.join(", ")}</p>}
        <div className="mt-4 flex flex-wrap gap-1.5">
          {(["Vize", "Final", "Butunleme"] as const).map((t) => {
            const ex = course.exams.find((e) => e.type === t);
            const cls = ex?.isCompleted
              ? "bg-emerald-100 text-emerald-800"
              : ex
                ? "bg-amber-100 text-amber-800"
                : "bg-stone-100 text-stone-500";
            return (
              <span key={t} className={`badge ${cls}`}>
                {ex?.isCompleted ? "✓ " : ex ? "… " : ""}
                {examTypeLabel[t]}
              </span>
            );
          })}
        </div>
        <p className="mt-3 text-xs text-stone-500">
          {done.length === 0 ? "Henüz tamamlanmış sınav yok" : `${done.length} sınav tamamlandı`}
          {course.canEvaluateTerm && " · Dönem değerlendirmesi açık"}
        </p>
      </div>
    </Link>
  );
}
