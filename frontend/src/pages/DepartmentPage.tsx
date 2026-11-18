import { useEffect, useState } from "react";
import { Link } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../api/client";
import type { Department, DeptCourse, DeptOverview } from "../api/rolesTypes";
import { useAuth } from "../auth/AuthContext";
import { Alert, ErrorText, Modal, PageHeader, Spinner } from "../components/ui";
import { useToast } from "../components/feedback";
import { courseRoleLabel, examTypeLabel, fmt, roleLabel, semesterLabel } from "../lib/labels";
import PasswordRequestsTab from "./admin/PasswordRequestsTab";
import UsersTab from "./admin/UsersTab";
import AuditTab from "./admin/AuditTab";
import BolognaTab from "./admin/BolognaTab";
import DepartmentReportSection from "../components/DepartmentReportSection"; // [RAPOR2]

const EXAMS = ["Vize", "Final", "Butunleme"] as const;

type Tab = "dersler" | "rapor" | "kullanici" | "sifre" | "islem" | "bologna";
const HEAD_TABS: { id: Tab; title: string }[] = [
  { id: "dersler", title: "Dersler" },
  { id: "rapor", title: "Bölüm Raporu" }, // [RAPOR2]
  { id: "kullanici", title: "Öğretim Elemanları" },
  { id: "sifre", title: "Şifre Talepleri" },
  { id: "bologna", title: "Bologna'dan Dersleri Getir" },
  { id: "islem", title: "İşlem Kayıtları" },
];

/**
 * [ROLLER] Bölüm paneli (/bolum). Bölüm başkanı: bölümün dersleri, sınav tamamlanma durumu, öğretim elemanı atama,
 * hesap ve şifre sıfırlama yönetimi (kurumsal kimlik servisi yokken). Dekanlık: raporlama amacıyla salt-okuma.
 */
export default function DepartmentPage() {
  const { user } = useAuth();
  const isHead = user?.role === "DepartmentHead";
  const [tab, setTab] = useState<Tab>("dersler");
  const [deptId, setDeptId] = useState<number | null>(null);
  const [year, setYear] = useState<string>("");

  const depts = useQuery({ queryKey: ["dept-list"], queryFn: () => api.get<Department[]>("/department/list") });
  useEffect(() => {
    if (!isHead && deptId === null && depts.data?.length) setDeptId(depts.data[0].id);
  }, [isHead, deptId, depts.data]);

  const ready = isHead || deptId !== null;
  const overview = useQuery({
    queryKey: ["dept-overview", deptId, year],
    enabled: ready,
    queryFn: () => api.get<DeptOverview>(`/department/overview?${new URLSearchParams({ ...(deptId ? { departmentId: String(deptId) } : {}), ...(year ? { year } : {}) })}`),
  });

  if (depts.isLoading) return <Spinner />;
  if (depts.error) return <ErrorText error={depts.error} />;
  if (!isHead && (depts.data?.length ?? 0) === 0) {
    return <Alert kind="info">Fakültede tanımlı bölüm yok. Yönetim panelindeki “Fakülte / Bölümler” sekmesinden bölüm ekleyin.</Alert>;
  }

  const o = overview.data;
  return (
    <div>
      <PageHeader
        title={o ? `Bölüm Paneli · ${o.department.name}` : "Bölüm Paneli"}
        subtitle={o ? `${o.facultyName}${o.department.headName ? ` · Bölüm başkanı: ${o.department.headName}` : ""}` : undefined}
        actions={
          <>
            {!isHead && (
              <select className="input w-auto" value={deptId ?? ""} onChange={(e) => { setDeptId(Number(e.target.value)); setYear(""); }} aria-label="Bölüm">
                {depts.data!.map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
              </select>
            )}
            {o && (
              <select className="input w-auto" value={o.year} onChange={(e) => setYear(e.target.value)} aria-label="Akademik yıl">
                <option value="all">Tüm yıllar</option>
                {o.years.map((y) => <option key={y} value={y}>{y} Akademik Yılı</option>)}
              </select>
            )}
          </>
        }
      />

      {isHead && (
        <div className="mb-6 flex flex-wrap gap-1 rounded-xl bg-stone-200/60 p-1">
          {HEAD_TABS.map((t) => (
            <button key={t.id} onClick={() => setTab(t.id)}
              className={`flex-1 rounded-lg px-4 py-2 text-sm font-medium transition ${tab === t.id ? "bg-white text-brand-dark shadow-sm" : "text-stone-600 hover:text-brand-dark"}`}>
              {t.title}
            </button>
          ))}
        </div>
      )}
      {!isHead && (
        <div className="mb-6"><Alert kind="info">Dekanlık görünümü: yalnızca raporlama amaçlı, salt-okuma.</Alert></div>
      )}

      {(!isHead || tab === "dersler") && (
        overview.isLoading ? <Spinner /> : overview.error ? <ErrorText error={overview.error} /> : o && <CoursesView overview={o} />
      )}
      {/* [RAPOR2] Bölüm raporu: başkanda ayrı sekme, dekanlıkta dersler listesinin altında */}
      {o && ((isHead && tab === "rapor") || !isHead) && <DepartmentReportSection deptId={isHead ? null : deptId} year={o.year} />}
      {isHead && tab === "kullanici" && <UsersTab />}
      {isHead && tab === "sifre" && <PasswordRequestsTab />}
      {isHead && tab === "bologna" && <BolognaTab />}
      {isHead && tab === "islem" && <AuditTab />}
    </div>
  );
}

function CoursesView({ overview }: { overview: DeptOverview }) {
  const [assign, setAssign] = useState<DeptCourse | null>(null);
  const courses = overview.courses;
  const totalExams = courses.reduce((n, c) => n + c.exams.length, 0);
  const doneExams = courses.reduce((n, c) => n + c.exams.filter((e) => e.isCompleted).length, 0);
  const noInstructor = courses.filter((c) => !c.instructors.some((i) => i.role === "Responsible")).length;

  return (
    <div className="space-y-4">
      <div className="grid gap-3 sm:grid-cols-3">
        <Tile label="Ders" value={courses.length} />
        <Tile label="Tamamlanan sınav" value={`${doneExams} / ${totalExams}`} sub="girilmiş sınavlar içinde" />
        <Tile label="Öğretim elemanı atanmamış ders" value={noInstructor} warn={noInstructor > 0} />
      </div>

      <div className="card overflow-x-auto p-0">
        <table className="table">
          <thead>
            <tr>
              <th>Ders</th>
              <th>Dönem</th>
              <th>Öğretim elemanları</th>
              <th>Sınav durumu</th>
              <th className="text-right">İşlem</th>
            </tr>
          </thead>
          <tbody>
            {courses.map((c) => (
              <tr key={c.id}>
                <td>
                  <div className="font-medium">{c.name}</div>
                  <div className="font-mono text-xs text-stone-500">{c.code}</div>
                </td>
                <td className="whitespace-nowrap text-xs">{c.academicYear}<br />{semesterLabel[c.semester]}</td>
                <td>
                  <div className="flex flex-wrap gap-1">
                    {c.instructors.map((i) => (
                      <span key={i.userId} className={`badge ${i.role === "Responsible" ? "bg-stone-100 text-stone-700" : "bg-sky-50 text-sky-700"}`} title={`${courseRoleLabel[i.role]} · ${i.email}`}>
                        {i.displayName}{i.role === "Assistant" && " (Yardımcı)"}
                      </span>
                    ))}
                    {c.instructors.length === 0 && <span className="text-xs text-red-600">Atanmadı</span>}
                  </div>
                </td>
                <td>
                  <div className="flex flex-wrap gap-1.5">
                    {EXAMS.map((t) => <ExamBadge key={t} type={t} exam={c.exams.find((e) => e.type === t)} />)}
                  </div>
                </td>
                <td className="text-right">
                  <div className="flex justify-end gap-2">
                    <Link to={`/ders/${c.id}`} className="btn-outline btn-sm">Aç</Link>
                    {overview.canAssign && <button className="btn-gold btn-sm" onClick={() => setAssign(c)}>Öğretim elemanı ata</button>}
                  </div>
                </td>
              </tr>
            ))}
            {courses.length === 0 && <tr><td colSpan={5} className="py-10 text-center text-stone-500">Bu dönemde bölümde ders yok.</td></tr>}
          </tbody>
        </table>
      </div>
      {assign && <AssignModal course={assign} overview={overview} onClose={() => setAssign(null)} />}
    </div>
  );
}

function Tile({ label, value, sub, warn }: { label: string; value: React.ReactNode; sub?: string; warn?: boolean }) {
  return (
    <div className="card px-5 py-4">
      <div className="text-xs text-stone-500">{label}</div>
      <div className={`mt-1 text-2xl font-semibold ${warn ? "text-red-600" : "text-stone-900"}`}>{value}</div>
      {sub && <div className="text-xs text-stone-400">{sub}</div>}
    </div>
  );
}

/** Sınavın tamamlanma durumu: girilmedi / kaçıncı adımda / tamamlandı. */
function ExamBadge({ type, exam }: { type: (typeof EXAMS)[number]; exam?: DeptCourse["exams"][number] }) {
  const name = examTypeLabel[type];
  if (!exam) return <span className="badge bg-stone-100 text-stone-500" title="Henüz girilmedi">{name} · —</span>;
  if (exam.isCompleted)
    return <span className="badge bg-emerald-100 text-emerald-800" title={`${exam.studentCount} öğrenci${exam.average !== null ? ` · ortalama ${fmt(exam.average)}` : ""}`}>{name} · Tamam</span>;
  return <span className="badge bg-amber-100 text-amber-800" title="Sınav girişi devam ediyor">{name} · {Math.min(exam.completedStep, 5)}/5 adım</span>;
}

function AssignModal({ course, overview, onClose }: { course: DeptCourse; overview: DeptOverview; onClose: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const [sel, setSel] = useState<Set<number>>(new Set(course.instructors.filter((i) => i.role === "Responsible").map((i) => i.userId)));
  const [q, setQ] = useState("");

  // Bölüm kullanıcıları + derste zaten görevli olup bölüm dışında kalanlar (korunabilir)
  const known = new Set(overview.people.map((p) => p.userId));
  const outside = course.instructors.filter((i) => i.role === "Responsible" && !known.has(i.userId));
  const people = [
    ...overview.people.map((p) => ({ id: p.userId, name: p.displayName, email: p.email, tag: p.role === "DepartmentHead" ? roleLabel.DepartmentHead : "" })),
    ...outside.map((i) => ({ id: i.userId, name: i.displayName, email: i.email, tag: "Bölüm dışı" })),
  ].filter((p) => !q || `${p.name} ${p.email}`.toLocaleLowerCase("tr").includes(q.toLocaleLowerCase("tr")));

  const save = useMutation({
    mutationFn: () => api.put(`/department/courses/${course.id}/instructors`, { userIds: [...sel] }),
    onSuccess: () => {
      toast.success(`${course.code} için öğretim elemanları güncellendi.`);
      qc.invalidateQueries({ queryKey: ["dept-overview"] });
      onClose();
    },
  });

  return (
    <Modal open title={`${course.code} · Öğretim elemanı ata`} onClose={onClose}
      footer={<>
        <button className="btn-outline" onClick={onClose}>Vazgeç</button>
        <button className="btn-primary" disabled={sel.size === 0 || save.isPending} onClick={() => save.mutate()}>Kaydet</button>
      </>}>
      <div className="space-y-3">
        <p className="text-sm text-stone-600">
          Dersin sorumlu öğretim elemanlarını seçin (bir veya birden fazla). Sorumlu, dersine yardımcı atayabilir; mevcut yardımcılar bu işlemden etkilenmez.
        </p>
        <input className="input" placeholder="Ad ya da e-posta ara…" value={q} onChange={(e) => setQ(e.target.value)} />
        <div className="max-h-64 overflow-y-auto rounded-lg border border-stone-200">
          {people.map((p) => (
            <label key={p.id} className="flex cursor-pointer items-center gap-3 border-b border-stone-100 px-3 py-2 text-sm last:border-0 hover:bg-stone-50">
              <input type="checkbox" checked={sel.has(p.id)}
                onChange={(e) => setSel((s) => { const n = new Set(s); if (e.target.checked) n.add(p.id); else n.delete(p.id); return n; })} />
              <span className="flex-1">{p.name}<span className="ml-2 text-xs text-stone-500">{p.email}</span></span>
              {p.tag && <span className="badge bg-orange-100 text-orange-800">{p.tag}</span>}
            </label>
          ))}
          {people.length === 0 && <p className="p-3 text-sm text-stone-500">Bölümde uygun kullanıcı yok. “Öğretim Elemanları” sekmesinden ekleyin.</p>}
        </div>
        <ErrorText error={save.error} />
      </div>
    </Modal>
  );
}
