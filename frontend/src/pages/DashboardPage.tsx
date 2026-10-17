import { useState } from "react";
import { Link } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../api/client";
import type { Course, Semester } from "../api/types";
import { useAuth } from "../auth/AuthContext";
import { ErrorText, Modal, PageHeader, Spinner } from "../components/ui";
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

      <NewCourseModal open={newOpen} onClose={() => setNewOpen(false)} year={year} />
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
          <span className="badge bg-brand-dark text-white">{course.code}</span>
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

function NewCourseModal({ open, onClose, year }: { open: boolean; onClose: () => void; year: string }) {
  const qc = useQueryClient();
  const [code, setCode] = useState("");
  const [name, setName] = useState("");
  const [semester, setSemester] = useState<Semester>(new Date().getMonth() >= 1 && new Date().getMonth() <= 6 ? "Bahar" : "Guz");

  const create = useMutation({
    mutationFn: () => api.post<Course>("/courses", { code, name, academicYear: year, semester }),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ["courses"] });
      qc.invalidateQueries({ queryKey: ["years"] });
      setCode("");
      setName("");
      onClose();
    },
  });

  return (
    <Modal open={open} title="Yeni Ders Ekle" onClose={onClose}
      footer={
        <>
          <button className="btn-outline" onClick={onClose}>Vazgeç</button>
          <button className="btn-primary" disabled={!code.trim() || !name.trim() || create.isPending} onClick={() => create.mutate()}>
            Dersi Oluştur
          </button>
        </>
      }>
      <div className="space-y-4">
        <div className="grid grid-cols-3 gap-3">
          <div>
            <label className="label">Ders kodu</label>
            <input className="input uppercase" value={code} onChange={(e) => setCode(e.target.value)} placeholder="BIL203" autoFocus />
          </div>
          <div className="col-span-2">
            <label className="label">Ders adı</label>
            <input className="input" value={name} onChange={(e) => setName(e.target.value)} placeholder="Veri Yapıları" />
          </div>
        </div>
        <div className="grid grid-cols-2 gap-3">
          <div>
            <label className="label">Akademik yıl</label>
            <input className="input bg-stone-50" value={year} readOnly />
          </div>
          <div>
            <label className="label">Dönem</label>
            <select className="input" value={semester} onChange={(e) => setSemester(e.target.value as Semester)}>
              <option value="Guz">Güz</option>
              <option value="Bahar">Bahar</option>
              <option value="Yaz">Yaz</option>
            </select>
          </div>
        </div>
        <ErrorText error={create.error} />
      </div>
    </Modal>
  );
}
