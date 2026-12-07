import { useEffect, useState } from "react";
import { Link } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../api/client";
import type { Department, DeptCatalogPending, DeptCourse, DeptOverview } from "../api/rolesTypes";
import { useAuth } from "../auth/AuthContext";
import { Alert, ErrorText, Modal, PageHeader, Spinner } from "../components/ui";
import { errorText, useToast } from "../components/feedback";
import { courseRoleLabel, examTypeLabel, fmt, roleLabel, semesterLabel } from "../lib/labels";
import DepartmentReportSection from "../components/DepartmentReportSection"; // [RAPOR2]

const EXAMS = ["Vize", "Final", "Butunleme"] as const;

/**
 * [ROLLER] Bölüm raporları: Bölüm Yönetimi ve Dekanlık Yönetimi sol menüsünde bir bölüm olarak açılır (embedded). Dekanlık fakültedeki bölümlerden birini seçer; bölüm başkanı kendi bölümünü görür.
 * Öğretim elemanı atama ekranı Bölüm Yönetimi sayfasındadır.
 */
export default function DepartmentPage({ embedded = false }: { embedded?: boolean }) {
  const { user } = useAuth();
  const isHead = user?.role === "DepartmentHead";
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
    return <Alert kind="info">Fakültede tanımlı bölüm yok. Dekanlık Yönetimi’nde soldaki “Fakülte ve bölümler” bölümünden bölüm ekleyin.</Alert>;
  }

  const o = overview.data;
  return (
    <div>
      {(() => {
        const actions = (<>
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
          </>);
        return embedded
          ? <div className="mb-6 flex flex-wrap items-center justify-end gap-2">{actions}</div>
          : <PageHeader title={o ? `Bölüm Raporları · ${o.department.name}` : "Bölüm Raporları"}
              subtitle={o ? `${o.facultyName}${o.department.headName ? ` · Bölüm başkanı: ${o.department.headName}` : ""}` : undefined}
              actions={actions} />;
      })()}

      {overview.isLoading ? <Spinner /> : overview.error ? <ErrorText error={overview.error} /> : o && <CoursesView overview={o} allowAssign={false} />}
      {o && <DepartmentReportSection deptId={isHead ? null : deptId} year={o.year} />}
    </div>
  );
}

/** Bölümün dersleri ve sınav durumu. allowAssign: öğretim elemanı atama düğmesi (yalnızca Bölüm Yönetimi). */
export function CoursesView({ overview, allowAssign = false }: { overview: DeptOverview; allowAssign?: boolean }) {
  const qc = useQueryClient();
  const toast = useToast();
  const [assign, setAssign] = useState<DeptCourse | null>(null);
  const [openPending, setOpenPending] = useState<DeptCatalogPending | null>(null);
  const courses = overview.courses;
  const pending = allowAssign ? overview.pending ?? [] : [];
  const totalExams = courses.reduce((n, c) => n + c.exams.length, 0);
  const doneExams = courses.reduce((n, c) => n + c.exams.filter((e) => e.isCompleted).length, 0);
  const noInstructor = courses.filter((c) => !c.instructors.some((i) => i.role === "Responsible")).length;
  const unmatched = pending.filter((p) => p.matchedUserId === null).length;
  const matched = pending.length - unmatched;

  const openMatched = useMutation({
    mutationFn: () => api.post<{ opened: number; skipped: number; errors: string[] }>("/department/catalog/open-matched", {
      year: overview.year, semester: overview.semester && overview.semester !== "all" ? overview.semester : null,
    }),
    onSuccess: (r) => {
      qc.invalidateQueries({ queryKey: ["dept-overview"] });
      if (r.errors.length) toast.error(`${r.opened} ders açıldı; ${r.errors.length} ders açılamadı: ${r.errors.slice(0, 3).join(" · ")}`);
      else toast.success(`${r.opened} ders açıldı; Bologna'daki koordinatörü sorumlu atandı.`);
    },
    onError: (e) => toast.error(errorText(e)),
  });

  return (
    <div className="space-y-4">
      <div className={`grid gap-3 ${pending.length ? "sm:grid-cols-4" : "sm:grid-cols-3"}`}>
        <Tile label="Açılmış ders" value={courses.length} />
        {pending.length > 0 && <Tile label="Katalogda olup açılmamış ders" value={pending.length} sub="Bologna kataloğundan" warn />}
        <Tile label="Tamamlanan sınav" value={`${doneExams} / ${totalExams}`} sub="girilmiş sınavlar içinde" />
        <Tile label="Öğretim elemanı atanmamış ders" value={noInstructor} warn={noInstructor > 0} />
      </div>

      {pending.length > 0 && (
        <Alert kind="warning">
          <div className="space-y-2">
            <p>
              Bölüm kataloğundaki {pending.length} ders bu dönem için sistemde henüz açılmamış.
              {unmatched > 0 && <> Bunların {unmatched} tanesinin Bologna'daki öğretim elemanı sisteme kayıtlı değil; adları gri yazıyla gösteriliyor. Hesaplarını "Öğretim elemanları ve yardımcılar" sekmesinden açabilirsiniz.</>}
            </p>
            {matched > 0 && (
              <button className="btn-gold btn-sm" disabled={openMatched.isPending} onClick={() => openMatched.mutate()}>
                {openMatched.isPending ? "Açılıyor…" : `Hocası eşleşen ${matched} dersi aç ve ata`}
              </button>
            )}
          </div>
        </Alert>
      )}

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
                    {allowAssign && overview.canAssign && <button className="btn-gold btn-sm" onClick={() => setAssign(c)}>Öğretim elemanı ata</button>}
                  </div>
                </td>
              </tr>
            ))}
            {pending.map((p) => (
              <tr key={`p${p.catalogCourseId}-${p.semester}`} className="bg-stone-50/60">
                <td>
                  <div className="font-medium">{p.name}</div>
                  <div className="font-mono text-xs text-stone-500">{p.code} <span className="badge ml-1 bg-stone-200 font-sans text-stone-600">Sistemde açılmadı</span></div>
                </td>
                <td className="whitespace-nowrap text-xs">{overview.year}<br />{semesterLabel[p.semester]} · {p.curriculumSemester}. yarıyıl</td>
                <td>
                  {p.matchedUserId !== null
                    ? <span className="badge bg-stone-100 text-stone-700" title={`Bologna: ${p.coordinator}`}>{p.matchedName}</span>
                    : <span className="text-xs italic text-stone-400" title="Bu ad sistemdeki bir hesapla eşleşmedi">{p.coordinator || "Bologna'da koordinatör yok"} (sisteme kayıtlı değil)</span>}
                </td>
                <td><span className="text-xs text-stone-400">Ders açılınca girilir</span></td>
                <td className="text-right">
                  <button className="btn-gold btn-sm" onClick={() => setOpenPending(p)}>Aç ve ata</button>
                </td>
              </tr>
            ))}
            {courses.length === 0 && pending.length === 0 && <tr><td colSpan={5} className="py-10 text-center text-stone-500">Bu dönemde bölümde ders yok.</td></tr>}
          </tbody>
        </table>
      </div>
      {assign && <AssignModal course={assign} overview={overview} onClose={() => setAssign(null)} />}
      {openPending && <AssignModal pending={openPending} overview={overview} onClose={() => setOpenPending(null)} />}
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

/** Bölüm başkanı: dersin sorumlu öğretim elemanlarını ve yardımcılarını (Yardımcı Öğretim Elemanı hesapları) birlikte seçer. */
export function AssignModal({ course: existing, pending, overview, onClose }: { course?: DeptCourse; pending?: DeptCatalogPending; overview: DeptOverview; onClose: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  // pending: katalogdaki ders seçili dönem için açılır ve atanır; adı eşleşen Bologna koordinatörü önceden seçilidir
  const course = existing ?? { id: 0, code: pending!.code, instructors: [] as DeptCourse["instructors"] };
  const [sel, setSel] = useState<Set<number>>(new Set(existing
    ? existing.instructors.filter((i) => i.role === "Responsible").map((i) => i.userId)
    : pending?.matchedUserId != null ? [pending.matchedUserId] : []));
  const [selA, setSelA] = useState<Set<number>>(new Set(course.instructors.filter((i) => i.role === "Assistant").map((i) => i.userId)));
  const [q, setQ] = useState("");

  // Bölüm kullanıcıları + derste zaten görevli olup bölüm dışında kalanlar (korunabilir)
  const known = new Set(overview.people.map((p) => p.userId));
  const outside = course.instructors.filter((i) => !known.has(i.userId));
  const matches = (name: string, email: string) => !q || `${name} ${email}`.toLocaleLowerCase("tr").includes(q.toLocaleLowerCase("tr"));
  const instructors = [
    ...overview.people.filter((p) => p.role !== "Assistant").map((p) => ({ id: p.userId, name: p.displayName, email: p.email, tag: p.role === "DepartmentHead" ? roleLabel.DepartmentHead : "" })),
    ...outside.filter((i) => i.role === "Responsible").map((i) => ({ id: i.userId, name: i.displayName, email: i.email, tag: "Bölüm dışı" })),
  ].filter((p) => matches(p.name, p.email));
  const assistants = [
    ...overview.people.filter((p) => p.role === "Assistant").map((p) => ({ id: p.userId, name: p.displayName, email: p.email, tag: "" })),
    ...outside.filter((i) => i.role === "Assistant").map((i) => ({ id: i.userId, name: i.displayName, email: i.email, tag: "Bölüm dışı" })),
  ].filter((p) => matches(p.name, p.email));

  const save = useMutation({
    mutationFn: () => pending
      ? api.post(`/department/catalog/courses/${pending.catalogCourseId}/open`, { year: overview.year, semester: pending.semester, userIds: [...sel], assistantUserIds: [...selA] })
      : api.put(`/department/courses/${course.id}/instructors`, { userIds: [...sel], assistantUserIds: [...selA] }),
    onSuccess: () => {
      toast.success(pending ? `${course.code} dersi ${overview.year} ${semesterLabel[pending.semester]} döneminde açıldı.` : `${course.code} için öğretim elemanları ve yardımcılar güncellendi.`);
      qc.invalidateQueries({ queryKey: ["dept-overview"] });
      onClose();
    },
  });

  const toggle = (set: Set<number>, put: (s: Set<number>) => void, id: number, on: boolean) => {
    const n = new Set(set);
    if (on) n.add(id); else n.delete(id);
    put(n);
  };

  const List = ({ items, selected, onToggle, empty }: { items: { id: number; name: string; email: string; tag: string }[]; selected: Set<number>; onToggle: (id: number, on: boolean) => void; empty: string }) => (
    <div className="max-h-48 overflow-y-auto rounded-lg border border-stone-200">
      {items.map((p) => (
        <label key={p.id} className="flex cursor-pointer items-center gap-3 border-b border-stone-100 px-3 py-2 text-sm last:border-0 hover:bg-stone-50">
          <input type="checkbox" checked={selected.has(p.id)} onChange={(e) => onToggle(p.id, e.target.checked)} />
          <span className="flex-1">{p.name}<span className="ml-2 text-xs text-stone-500">{p.email}</span></span>
          {p.tag && <span className="badge bg-orange-100 text-orange-800">{p.tag}</span>}
        </label>
      ))}
      {items.length === 0 && <p className="p-3 text-sm text-stone-500">{empty}</p>}
    </div>
  );

  return (
    <Modal open title={pending ? `${course.code} · Dersi aç ve ata` : `${course.code} · Öğretim elemanı ve yardımcı ata`} onClose={onClose}
      footer={<>
        <button className="btn-outline" onClick={onClose}>Vazgeç</button>
        <button className="btn-primary" disabled={sel.size === 0 || save.isPending} onClick={() => save.mutate()}>Kaydet</button>
      </>}>
      <div className="space-y-4">
        {pending && (
          <Alert kind="info">
            {pending.name} dersi {overview.year} {semesterLabel[pending.semester]} döneminde açılacak ({pending.curriculumSemester}. yarıyıl, {pending.ects} AKTS).
            Bologna'daki koordinatör: {pending.coordinator || "yok"}{pending.matchedUserId !== null ? " (sistemdeki hesapla eşleşti, seçili)." : " (sistemde kayıtlı değil)."}
          </Alert>
        )}
        <p className="text-sm text-stone-600">
          Dersin sorumlu öğretim elemanlarını (bir veya birden fazla) ve yardımcılarını seçin. Yardımcılar yalnızca Yardımcı Öğretim Elemanı hesaplarından seçilir;
          yardımcı hesabını bu bölümde Öğretim elemanları ve yardımcılar sekmesinden açabilirsiniz.
        </p>
        <input className="input" placeholder="Ad ya da e-posta ara…" value={q} onChange={(e) => setQ(e.target.value)} />
        <div>
          <p className="mb-1.5 text-sm font-medium text-stone-700">Sorumlu öğretim elemanları</p>
          <List items={instructors} selected={sel} onToggle={(id, on) => toggle(sel, setSel, id, on)} empty="Bölümde uygun öğretim elemanı yok." />
        </div>
        <div>
          <p className="mb-1.5 text-sm font-medium text-stone-700">Yardımcılar</p>
          <List items={assistants} selected={selA} onToggle={(id, on) => toggle(selA, setSelA, id, on)} empty="Bölümde Yardımcı Öğretim Elemanı hesabı yok." />
        </div>
        <ErrorText error={save.error} />
      </div>
    </Modal>
  );
}
