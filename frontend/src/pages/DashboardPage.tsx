import { useState } from "react";
import { Link } from "react-router-dom";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api/client";
import type { Course } from "../api/types";
import { CourseFormModal } from "../components/CourseFormModal";
import { useAuth } from "../auth/AuthContext";
import { ErrorText, PageHeader, Spinner } from "../components/ui";
import { currentAcademicYear, examTypeLabel, semesterLabel } from "../lib/labels";

/** Ders Panosu: seçilen akademik yıla ait dersler kart hâlinde. */
export default function DashboardPage() {
  const { user } = useAuth();
  const [year, setYear] = useState(currentAcademicYear());
  const [all, setAll] = useState(false);
  const [newOpen, setNewOpen] = useState(false);

  const years = useQuery({ queryKey: ["years"], queryFn: () => api.get<string[]>("/courses/years") });
  const courses = useQuery({
    queryKey: ["courses", year, all],
    queryFn: () => api.get<Course[]>(`/courses?year=${encodeURIComponent(year)}&all=${all}`),
  });

  return (
    <div>
      <PageHeader
        title="Ders Panosu"
        subtitle="Bir derse tıklayarak sınav girişine başlayın."
        actions={
          <>
            <select className="input w-auto" value={year} onChange={(e) => setYear(e.target.value)} aria-label="Akademik yıl">
              {(years.data ?? [year]).map((y) => (
                <option key={y} value={y}>{y} Akademik Yılı</option>
              ))}
            </select>
            {user?.role === "AdminInstructor" && (
              <label className="flex items-center gap-2 rounded-lg border border-stone-300 bg-white px-3 text-sm">
                <input type="checkbox" checked={all} onChange={(e) => setAll(e.target.checked)} />
                Tüm dersler
              </label>
            )}
            <button className="btn-gold" onClick={() => setNewOpen(true)}>+ Yeni Ders Ekle</button>
          </>
        }
      />

      {courses.isLoading ? (
        <Spinner />
      ) : courses.error ? (
        <ErrorText error={courses.error} />
      ) : courses.data!.length === 0 ? (
        <div className="card flex flex-col items-center gap-3 px-6 py-16 text-center">
          <p className="text-stone-600">{year} akademik yılında henüz dersiniz yok.</p>
          <button className="btn-gold" onClick={() => setNewOpen(true)}>+ Yeni Ders Ekle</button>
        </div>
      ) : (
        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
          {courses.data!.map((c) => (
            <CourseCard key={c.id} course={c} />
          ))}
        </div>
      )}

      <CourseFormModal open={newOpen} onClose={() => setNewOpen(false)} year={year} />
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
          <span className="text-xs text-stone-500">{semesterLabel[course.semester]} dönemi</span>
        </div>
        <h2 className="mt-3 group-hover:underline">{course.name}</h2>
        {!course.isMine && <p className="mt-1 text-xs text-stone-500">Eğitmen: {course.instructors.join(", ")}</p>}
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
