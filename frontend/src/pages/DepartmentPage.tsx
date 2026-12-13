import { useEffect, useMemo, useState } from "react";
import { Link } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../api/client";
import type { Department, DeptCatalogPending, DeptCourse, DeptOverview, FacultyPerson } from "../api/rolesTypes";
import type { Semester } from "../api/types";
import { useAuth } from "../auth/AuthContext";
import { Alert, ErrorText, Modal, PageHeader, Spinner } from "../components/ui";
import { errorText, useToast } from "../components/feedback";
import { courseRoleLabel, examTypeLabel, fmt, roleLabel, semesterLabel } from "../lib/labels";
import { reportStatusLabel } from "../components/ReportFlow"; // [RAPOR]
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
    refetchOnMount: "always",
    refetchOnWindowFocus: true,
  });

  if (depts.isLoading) return <Spinner />;
  if (depts.error) return <ErrorText error={depts.error} />;
  if (!isHead && (depts.data?.length ?? 0) === 0) {
    return <Alert kind="info">Fakültede tanımlı bölüm yok. Dekanlık Yönetimi’nde soldaki “Bölümler” bölümünden bölüm ekleyin.</Alert>;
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
          ? <div data-tour="bolum-rapor-yil" className="mb-6 flex flex-wrap items-center justify-end gap-2">{actions}</div>
          : <PageHeader title={o ? `Bölüm Raporları · ${o.department.name}` : "Bölüm Raporları"}
              subtitle={o ? `${o.facultyName}${o.department.headName ? ` · Bölüm başkanı: ${o.department.headName}` : ""}` : undefined}
              actions={actions} />;
      })()}

      {overview.isLoading ? <Spinner /> : overview.error ? <ErrorText error={overview.error} /> : o && <CoursesView overview={o} allowAssign={false} />}
      {o && <div data-tour="bolum-rapor"><DepartmentReportSection deptId={isHead ? null : deptId} year={o.year} /></div>}
    </div>
  );
}

/** Bölümün dersleri ve sınav durumu. allowAssign: öğretim elemanı atama düğmesi (yalnızca Bölüm Yönetimi). */
type Row =
  | { kind: "course"; key: string; name: string; code: string; year: string; yy: number | null; semester: Semester; closed: boolean; who: string; course: DeptCourse }
  | { kind: "pending"; key: string; name: string; code: string; year: string; yy: number | null; semester: Semester; closed: boolean; who: string; pending: DeptCatalogPending };
type SortKey = "name" | "who";

/**
 * Bölümün dersleri ve sınav durumu. allowAssign: bölüm başkanı (atama düğmeleri, katalogda olup açılmamış dersler).
 * showClosed: false ise kapalı dersler (açılmamış katalog dersleri + kapatılmış/arşivlenmiş dönem dersleri) gizlenir; verilmezse hepsi görünür.
 * allTerms: "Tümü" seçili (dönem sütununda yıl da yazar).
 */
export function CoursesView({ overview, allowAssign = false, showClosed, allTerms }: { overview: DeptOverview; allowAssign?: boolean; showClosed?: boolean; allTerms?: boolean }) {
  const { user } = useAuth();   // [ROLLER] "Aç" yalnızca başkanın kendi verdiği derslerde
  const qc = useQueryClient();
  const toast = useToast();
  const [assign, setAssign] = useState<DeptCourse | null>(null);
  const [openPending, setOpenPending] = useState<DeptCatalogPending | null>(null);
  const [sort, setSort] = useState<{ key: SortKey; dir: 1 | -1 } | null>(null);
  const courses = overview.courses;
  // 14.12.2026: Dersleri Güncelle'de pasife alınan katalog dersleri bu sayfada hiç görünmez (Kapalı dersler süzgecinde de)
  const pending = allowAssign ? (overview.pending ?? []).filter((p) => !p.courseClosed) : [];
  const totalExams = courses.reduce((n, c) => n + c.exams.length, 0);
  const doneExams = courses.reduce((n, c) => n + c.exams.filter((e) => e.isCompleted).length, 0);
  const noInstructor = courses.filter((c) => !c.instructors.some((i) => i.role === "Responsible")).length;
  const unmatched = pending.filter((p) => p.matchedUserId === null).length;
  const matched = pending.length - unmatched;
  const showYear = allTerms ?? overview.year === "all";

  // Uyarı kapatılabilir; ders sayıları değişince yeniden görünür
  const warnKey = `sd_pending_warn_${overview.department.id}_${overview.year}_${overview.semester}_${pending.length}_${unmatched}`;
  const [warnHidden, setWarnHidden] = useState(() => { try { return localStorage.getItem(warnKey) === "1"; } catch { return false; } });
  useEffect(() => { try { setWarnHidden(localStorage.getItem(warnKey) === "1"); } catch { setWarnHidden(false); } }, [warnKey]);
  const hideWarn = () => { setWarnHidden(true); try { localStorage.setItem(warnKey, "1"); } catch { /* yoksay */ } };

  const openMatched = useMutation({
    mutationFn: () => api.post<{ opened: number; skipped: number; errors: string[] }>("/department/catalog/open-matched", {
      year: overview.year === "all" ? pending[0]?.year : overview.year,
      semester: overview.semester && overview.semester !== "all" ? overview.semester : null,
    }),
    onSuccess: (r) => {
      qc.invalidateQueries({ queryKey: ["dept-overview"] });
      if (r.errors.length) toast.error(`${r.opened} ders açıldı; ${r.errors.length} ders açılamadı: ${r.errors.slice(0, 3).join(" · ")}`);
      else toast.success(`${r.opened} ders açıldı; Bologna'daki koordinatörü sorumlu atandı.`);
    },
    onError: (e) => toast.error(errorText(e)),
  });

  const rows = useMemo<Row[]>(() => {
    const list: Row[] = [
      ...courses.map((c): Row => ({
        kind: "course", key: `c${c.id}`, name: c.name, code: c.code, year: c.academicYear, yy: c.curriculumSemester ?? null, semester: c.semester,
        closed: !!c.termClosed, who: c.instructors.find((i) => i.role === "Responsible")?.displayName ?? "", course: c,
      })),
      ...pending.map((p): Row => ({
        kind: "pending", key: `p${p.catalogCourseId}-${p.semester}`, name: p.name, code: p.code, year: p.year || overview.year, yy: p.curriculumSemester,
        semester: p.semester, closed: true, who: p.matchedName ?? p.coordinator, pending: p,
      })),
    ]
      // Pasif katalog dersinin daha önce açılmış dönem kaydı yalnızca girilmiş sınavı varsa görünür (veri kaybolmasın)
      .filter((r) => r.kind !== "course" || !r.course.courseClosed || r.course.exams.length > 0)
      .filter((r) => showClosed !== false || !r.closed);
    const cmp = (a: Row, b: Row): number => {
      if (!sort) return a.code.localeCompare(b.code);
      const v = sort.key === "name" ? a.name.localeCompare(b.name, "tr") : (a.who || "￿").localeCompare(b.who || "￿", "tr");
      return v * sort.dir || a.code.localeCompare(b.code);
    };
    return list.sort(cmp);
  }, [courses, pending, showClosed, sort, overview.year]);

  // 14.12.2026: dönem sütunu yerine her akademik yıl ayrı blok, içinde her müfredat dönemi ayrı tablo (Dersleri Güncelle'deki gibi)
  const semOrder = (r: Row) => r.yy ?? (r.semester === "Guz" ? 1 : r.semester === "Bahar" ? 2 : 99);
  const groupKey = (r: Row) => r.yy ? `y${r.yy}` : `s${r.semester}`;
  const groupTitle = (r: Row) => r.yy ? `${r.yy}. dönem` : `${semesterLabel[r.semester]} dönemi`;
  const years = Array.from(new Set(rows.map((r) => r.year))).sort((a, b) => b.localeCompare(a));
  const blocks = years.map((y) => {
    const inYear = rows.filter((r) => r.year === y);
    const keys = Array.from(new Set(inYear.sort((a, b) => semOrder(a) - semOrder(b)).map(groupKey)));
    return { year: y, groups: keys.map((k) => { const list = inYear.filter((r) => groupKey(r) === k); return { key: k, title: groupTitle(list[0]), semester: list[0].semester, list }; }) };
  });
  const termsInYear = (b: (typeof blocks)[number]) => Array.from(new Set(b.groups.map((g) => g.semester))).map((x) => semesterLabel[x]).join(", ");

  const hiddenCount = courses.length + pending.length - rows.length;
  const SortTh = ({ k, children }: { k: SortKey; children: React.ReactNode }) => {
    const on = sort?.key === k;
    return (
      <th>
        <button className={`inline-flex items-center gap-1 hover:text-stone-900 ${on ? "text-orange-700" : ""}`}
          onClick={() => setSort(on ? (sort!.dir === 1 ? { key: k, dir: -1 } : null) : { key: k, dir: 1 })} title="Sırala">
          {children}<span aria-hidden className="text-[10px]">{on ? (sort!.dir === 1 ? "▲" : "▼") : "↕"}</span>
        </button>
      </th>
    );
  };

  const rowEl = (r: Row) => r.kind === "course" ? (
              <tr key={r.key} className={r.closed ? "bg-stone-50/60" : undefined}>
                <td>
                  <div className="font-medium">{r.name}</div>
                  <div className="font-mono text-xs text-stone-500">{r.code}
                    {r.course.termClosed && <span className="badge ml-2 bg-stone-200 font-sans text-stone-600">Kapalı dönem</span>}
                    {r.course.courseClosed && <span className="badge ml-2 bg-stone-200 font-sans text-stone-600" title="Ders Dersleri Güncelle sayfasında pasife alındı; girilmiş sınavları olduğu için listede kalır">Pasif ders</span>}
                  </div>
                </td>
                <td>
                  {/* Hocalar alt alta */}
                  <div className="flex flex-col items-start gap-1">
                    {r.course.instructors.map((i) => (
                      <span key={i.userId} className={`badge ${i.role === "Responsible" ? "bg-stone-100 text-stone-700" : "bg-sky-50 text-sky-700"}`} title={`${courseRoleLabel[i.role]} · ${i.email}`}>
                        {i.displayName}{i.role === "Assistant" && " (Asistan)"}
                      </span>
                    ))}
                    {r.course.instructors.length === 0 && <span className="text-xs text-red-600">Atanmadı</span>}
                  </div>
                </td>
                <td>
                  <div className="flex flex-wrap gap-1.5">
                    {EXAMS.map((t) => <ExamBadge key={t} type={t} exam={r.course.exams.find((e) => e.type === t)} />)}
                  </div>
                </td>
                <td className="text-right">
                  <div className="flex justify-end gap-2">
                    {/* [ROLLER] Bölüm başkanı yalnızca kendi verdiği dersin sayfasını açar */}
                    {r.course.instructors.some((i) => i.userId === user?.id) && <Link to={`/ders/${r.course.id}`} className="btn-outline btn-sm">Aç</Link>}
                    {allowAssign && overview.canAssign && <button className="btn-gold btn-sm whitespace-nowrap" onClick={() => setAssign(r.course)}>Öğretim elemanı ata</button>}
                  </div>
                </td>
              </tr>
            ) : (
              <tr key={r.key} className="bg-stone-50/60">
                <td>
                  <div className="font-medium">{r.name}</div>
                  <div className="font-mono text-xs text-stone-500">{r.code} <span className="badge ml-1 bg-stone-200 font-sans text-stone-600">Sistemde açılmadı</span></div>
                </td>
                <td>
                  {r.pending.matchedUserId !== null
                    ? <span className="badge bg-stone-100 text-stone-700" title={`Bologna: ${r.pending.coordinator}`}>{r.pending.matchedName}</span>
                    : !r.pending.coordinator || r.pending.coordinator.trim() === "-"
                      ? <span className="text-xs italic text-stone-400">Bologna'da koordinatör yok</span>
                      : <span className="text-xs italic text-stone-400" title="Bu ad sistemdeki bir hesapla eşleşmedi">{r.pending.coordinator} (sisteme kayıtlı değil)</span>}
                </td>
                <td><span className="text-xs text-stone-400">Ders açılınca girilir</span></td>
                <td className="text-right">
                  <button className="btn-gold btn-sm" onClick={() => setOpenPending(r.pending)}>Aç ve ata</button>
                </td>
              </tr>
            );

  return (
    <div className="space-y-4">
      <div className={`grid gap-3 ${pending.length ? "sm:grid-cols-4" : "sm:grid-cols-3"}`}>
        <Tile label="Açılmış ders" value={courses.length} />
        {pending.length > 0 && <Tile label="Katalogda olup açılmamış ders" value={pending.length} sub="Bologna kataloğundan" warn />}
        <Tile label="Tamamlanan sınav" value={`${doneExams} / ${totalExams}`} sub="girilmiş sınavlar içinde" />
        <Tile label="Öğretim elemanı atanmamış ders" value={noInstructor} warn={noInstructor > 0} />
      </div>

      {pending.length > 0 && !warnHidden && (
        <div className="flex gap-3 rounded-xl border border-amber-200 bg-amber-50 px-4 py-3 text-sm leading-relaxed text-amber-900">
          <div className="flex-1 space-y-2">
            <p>
              Bölüm kataloğundaki {pending.length} ders {overview.year === "all" ? `${pending[0]?.year} yılı için` : "bu dönem için"} sistemde henüz açılmamış.
            </p>
            {matched > 0 && (
              <button className="btn-gold btn-sm" disabled={openMatched.isPending} onClick={() => openMatched.mutate()}>
                {openMatched.isPending ? "Açılıyor…" : `Hocası eşleşen ${matched} dersi aç ve ata`}
              </button>
            )}
          </div>
          <button onClick={hideWarn} aria-label="Uyarıyı kapat" title="Uyarıyı kapat" className="h-7 w-7 shrink-0 rounded-lg text-lg leading-none text-amber-700 hover:bg-amber-100">×</button>
        </div>
      )}

      {rows.length === 0 ? (
        <div data-tour="ders-tablo" className="card py-10 text-center text-stone-500">
          {hiddenCount > 0 ? `Bu görünümde açık ders yok. ${hiddenCount} kapalı dersi görmek için "Kapalı dersler" düğmesine basın.` : "Bu dönemde bölümde ders yok."}
        </div>
      ) : (
        <div data-tour="ders-tablo" className="space-y-10">
          {blocks.map((b) => (
            <div key={b.year} className="space-y-6">
              {(showYear || blocks.length > 1) && (
                <div className="flex items-baseline gap-3 rounded-xl bg-stone-100 px-4 py-2.5">
                  <h2 className="text-lg font-semibold text-stone-900">{b.year} Akademik Yılı</h2>
                  <span className="text-sm text-stone-500">{termsInYear(b)} · {b.groups.reduce((n, g) => n + g.list.length, 0)} ders</span>
                </div>
              )}
              {b.groups.map((g) => (
                <section key={g.key}>
                  <div className="mb-2 flex items-baseline gap-3 border-l-4 border-orange-500 pl-3">
                    <h3 className="text-base font-semibold text-stone-900">{g.title}</h3>
                    <span className="text-sm text-stone-500">{g.key.startsWith("y") ? `${semesterLabel[g.semester]} · ` : ""}{g.list.length} ders</span>
                  </div>
                  <div className="card overflow-x-auto p-0">
                    {/* Bütün dönem tablolarında sütunlar aynı hizada */}
                    <table className="table table-fixed">
                      <colgroup><col className="w-[34%]" /><col className="w-[24%]" /><col className="w-[24%]" /><col className="w-[18%]" /></colgroup>
                      <thead>
                                  <tr>
                                    <SortTh k="name">Ders</SortTh>
                                    <SortTh k="who">Öğretim elemanları</SortTh>
                                    <th>Sınav durumu</th>
                                    <th className="text-right">İşlem</th>
                                  </tr>
                                </thead>
                      <tbody>
                        {g.list.map(rowEl)}
                      </tbody>
                    </table>
                  </div>
                </section>
              ))}
            </div>
          ))}
        </div>
      )}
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

/** Sınav durumu: gri girilmedi, sarı başlandı (tamamlanmadı), yeşil tamamlandı. [RAPOR] Tamamlanmış sınavda rapor durumu da yazılır; Taslak raporun bağlantısı verilmez. */
function ExamBadge({ type, exam }: { type: (typeof EXAMS)[number]; exam?: DeptCourse["exams"][number] }) {
  const name = examTypeLabel[type];
  if (!exam) return <span className="badge bg-stone-100 text-stone-500" title="Henüz girilmedi">{name}</span>;
  if (exam.isCompleted) {
    const st = exam.reportStatus ?? "Draft";
    const info = `Tamamlandı · ${exam.studentCount} öğrenci${exam.average !== null ? ` · ortalama ${fmt(exam.average)}` : ""}`;
    if (!(exam.canOpenReport ?? st !== "Draft"))
      return <span className="badge bg-stone-100 text-stone-600 ring-1 ring-emerald-200" title={`${info} · Rapor gönderilmedi`}>{name} · {reportStatusLabel.Draft}</span>;
    return (
      <Link to={`/sinav/${exam.examId}/rapor`} className={`badge hover:underline ${st === "RevisionRequested" ? "bg-orange-100 text-orange-800" : st === "Draft" ? "bg-stone-100 text-stone-600 ring-1 ring-emerald-200" : "bg-emerald-100 text-emerald-800"}`}
        title={`${info} · Rapor: ${reportStatusLabel[st]}`}>{name} · {reportStatusLabel[st]}</Link>
    );
  }
  return <span className="badge bg-amber-100 text-amber-800" title="Sınav girişi başladı, tamamlanmadı">{name}</span>;
}

export function AssignModal({ course: existing, pending, overview, onClose }: { course?: DeptCourse; pending?: DeptCatalogPending; overview: DeptOverview; onClose: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  // pending: katalogdaki ders seçili dönem için açılır ve atanır; adı eşleşen Bologna koordinatörü önceden seçilidir
  const course = existing ?? { id: 0, code: pending!.code, instructors: [] as DeptCourse["instructors"] };
  // Asistan hesabı sorumlu olamaz: eski kayıtta sorumlu görünse bile asistanlar listesinde seçili gelir
  const assistantIds = new Set(overview.people.filter((p) => p.role === "Assistant").map((p) => p.userId));
  const [sel, setSel] = useState<Set<number>>(new Set((existing
    ? existing.instructors.filter((i) => i.role === "Responsible").map((i) => i.userId)
    : pending?.matchedUserId != null ? [pending.matchedUserId] : []).filter((id) => !assistantIds.has(id))));
  const [selA, setSelA] = useState<Set<number>>(new Set(course.instructors
    .filter((i) => i.role === "Assistant" || assistantIds.has(i.userId)).map((i) => i.userId)));
  const [q, setQ] = useState("");
  // 13.12.2026: "Fakültedeki tüm öğretim elemanları": başka bölümdeki hoca da sorumlu atanabilir
  const [wide, setWide] = useState(false);
  const faculty = useQuery({
    queryKey: ["faculty-people"],
    queryFn: () => api.get<FacultyPerson[]>("/department/faculty-people"),
    enabled: wide && overview.canAssign,
  });

  // Bölüm kullanıcıları + derste zaten görevli olup bölüm dışında kalanlar (korunabilir)
  const known = new Set(overview.people.map((p) => p.userId));
  const outside = course.instructors.filter((i) => !known.has(i.userId));
  const matches = (name: string, email: string) => !q || `${name} ${email}`.toLocaleLowerCase("tr").includes(q.toLocaleLowerCase("tr"));
  const own = overview.people.filter((p) => p.role !== "Assistant").map((p) => ({ id: p.userId, name: p.displayName, email: p.email, tag: p.role === "DepartmentHead" ? roleLabel.DepartmentHead : "" }));
  // Diğer bölümlerin hocaları bölüm adı etiketiyle, bölüm ve ada göre sıralı; bu derse zaten atanmış olanlar en üstte
  const others = wide
    ? (faculty.data ?? []).filter((p) => !known.has(p.userId))
        .map((p) => ({ id: p.userId, name: p.displayName, email: p.email, tag: p.departmentName }))
        .sort((a, b) => a.tag.localeCompare(b.tag, "tr") || a.name.localeCompare(b.name, "tr"))
    : [];
  const instructors = [
    ...others.filter((o) => sel.has(o.id)),
    ...own,
    ...others.filter((o) => !sel.has(o.id)),
    ...outside.filter((i) => i.role === "Responsible" && !others.some((o) => o.id === i.userId)).map((i) => ({ id: i.userId, name: i.displayName, email: i.email, tag: "Bölüm dışı" })),
  ].filter((p) => matches(p.name, p.email));
  const assistants = [
    ...overview.people.filter((p) => p.role === "Assistant").map((p) => ({ id: p.userId, name: p.displayName, email: p.email, tag: "" })),
    ...outside.filter((i) => i.role === "Assistant").map((i) => ({ id: i.userId, name: i.displayName, email: i.email, tag: "Bölüm dışı" })),
  ].filter((p) => matches(p.name, p.email));

  const save = useMutation({
    mutationFn: () => pending
      ? api.post(`/department/catalog/courses/${pending.catalogCourseId}/open`, { year: pending.year || overview.year, semester: pending.semester, userIds: [...sel], assistantUserIds: [...selA] })
      : api.put(`/department/courses/${course.id}/instructors`, { userIds: [...sel], assistantUserIds: [...selA] }),
    onSuccess: () => {
      toast.success(pending ? `${course.code} dersi ${pending.year || overview.year} ${semesterLabel[pending.semester]} döneminde açıldı.` : `${course.code} için öğretim elemanları ve asistanlar güncellendi.`);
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
    <Modal open title={pending ? `${course.code} · Dersi aç ve ata` : `${course.code} · Öğretim elemanı ve asistan ata`} onClose={onClose}
      footer={<>
        <button className="btn-outline" onClick={onClose}>Vazgeç</button>
        <button className="btn-primary" disabled={(!pending && sel.size === 0) || save.isPending} onClick={() => save.mutate()}>{pending ? "Dersi aç" : "Kaydet"}</button>
      </>}>
      <div className="space-y-4">
        {pending && (
          pending.matchedUserId === null && pending.coordinator ? (
            <Alert kind="info">Bu dersin öğretim elemanı Bologna'da {pending.coordinator} olarak görünüyor, ancak sistemde kayıtlı değil.</Alert>
          ) : null
        )}
        <input className="input" placeholder="Ad ya da e-posta ara…" value={q} onChange={(e) => setQ(e.target.value)} />
        <div>
          <div className="mb-1.5 flex flex-wrap items-center justify-between gap-2">
            <p className="text-sm font-medium text-stone-700">Sorumlu öğretim elemanları</p>
            {overview.canAssign && (
              <label className="flex cursor-pointer items-center gap-2 text-xs text-stone-600" title="Fakültedeki diğer bölümlerin öğretim elemanlarını da listeler">
                <input type="checkbox" checked={wide} onChange={(e) => setWide(e.target.checked)} />
                Fakültedeki tüm öğretim elemanları
              </label>
            )}
          </div>
          {wide && faculty.isLoading && <p className="mb-1 text-xs text-stone-500">Fakültedeki öğretim elemanları yükleniyor…</p>}
          <List items={instructors} selected={sel} onToggle={(id, on) => toggle(sel, setSel, id, on)} empty="Bölümde uygun öğretim elemanı yok." />
        </div>
        <div>
          <p className="mb-1.5 text-sm font-medium text-stone-700">Asistanlar</p>
          <List items={assistants} selected={selA} onToggle={(id, on) => toggle(selA, setSelA, id, on)} empty="Bölümde Asistan hesabı yok." />
        </div>
        <ErrorText error={save.error} />
      </div>
    </Modal>
  );
}
