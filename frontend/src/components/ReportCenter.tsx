// [RAPOR] Bölüm başkanı ve dekanlık rapor merkezi (kullanıcı 3 taslaktan A'yı, sekmeli merkezi seçti).
// Üstte yıl/dönem süzgeci (dekanda bölüm de), altında sekmeler. Bütün sayılar yalnızca gönderilmiş raporlardan hesaplanır.
import { Fragment, useState, type ReactNode } from "react";
import { Link } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Bar, BarChart, CartesianGrid, Legend, Line, LineChart, ReferenceLine, ResponsiveContainer, Tooltip as ReTooltip, XAxis, YAxis } from "recharts";
import { api } from "../api/client";
import type { Department } from "../api/rolesTypes";
import type {
  AccProgramRow, Accreditation, Alerts, Bottlenecks, Consistency, Curriculum, FacultyCompare, Inbox, InboxItem, Kpi,
} from "../api/reportCenterTypes";
import { Alert, ErrorText, Modal, Spinner } from "./ui";
import { FormatMenu } from "./FormatMenu";
import { Accordion, SemesterSelect, TermAccordion, groupByTerm, pct } from "./OrgReportParts";
import { ReportStatusBadge } from "./ReportFlow";
import { errorText, useToast } from "./feedback";
import { currentAcademicYear, fmt, semesterLabel } from "../lib/labels";

const GRID = "#f1f0ef";
const AXIS = { fontSize: 11, fill: "#78716c" };
const TIP = { borderRadius: 8, border: "1px solid #e7e5e4", fontSize: 12 };
const SERIES = ["#f97316", "#3b82f6", "#10b981", "#a855f7", "#eab308", "#ef4444", "#14b8a6", "#6366f1"];

function yearOptions(): string[] {
  const start = Number(currentAcademicYear().slice(0, 4));
  return Array.from({ length: 8 }, (_, i) => `${start + 1 - i}-${start + 2 - i}`);
}

type Filters = { year: string; semester: string; departmentId: number | null };
const qs = (f: Filters, extra: Record<string, string> = {}) => new URLSearchParams({
  year: f.year, ...(f.semester ? { semester: f.semester } : {}), ...(f.departmentId ? { departmentId: String(f.departmentId) } : {}), ...extra,
}).toString();

interface Tab { id: string; title: string; render: (f: Filters) => ReactNode; ownFilters?: boolean; needsDept?: boolean; noDept?: boolean }

function Center({ tabs, storageKey, dean }: { tabs: Tab[]; storageKey: string; dean: boolean }) {
  const [sel, setSel] = useState<string>(() => {
    try { const v = localStorage.getItem(storageKey); if (v && tabs.some((t) => t.id === v)) return v; } catch { /* yok */ }
    return tabs[0].id;
  });
  const [f, setF] = useState<Filters>({ year: currentAcademicYear(), semester: "", departmentId: null });
  const depts = useQuery({ queryKey: ["dept-list"], queryFn: () => api.get<Department[]>("/department/list"), enabled: dean });
  const tab = tabs.find((t) => t.id === sel) ?? tabs[0];
  const choose = (id: string) => { setSel(id); try { localStorage.setItem(storageKey, id); } catch { /* yok */ } };
  // Tek bölüm isteyen sekmede dekan bölüm seçmediyse ilk bölüm kullanılır
  const deptForTab = tab.needsDept && dean && f.departmentId === null ? depts.data?.[0]?.id ?? null : f.departmentId;
  const eff = { ...f, departmentId: deptForTab };

  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <div data-tour="rapor-sekmeler" className="inline-flex flex-wrap rounded-xl border border-stone-200 bg-stone-50 p-1" role="tablist" aria-label="Rapor türü">
          {tabs.map((t) => (
            <button key={t.id} role="tab" aria-selected={t.id === tab.id} onClick={() => choose(t.id)}
              className={`whitespace-nowrap rounded-lg px-3 py-1.5 text-sm font-medium transition ${t.id === tab.id ? "bg-orange-500 text-white shadow-sm" : "text-stone-600 hover:text-stone-900"}`}>
              {t.title}
            </button>
          ))}
        </div>
        {!tab.ownFilters && (
          <div data-tour="rapor-suzgec" className="flex flex-wrap gap-2">
            {dean && !tab.noDept && (
              <select className="input w-auto" value={deptForTab ?? ""} aria-label="Bölüm"
                onChange={(e) => setF((x) => ({ ...x, departmentId: e.target.value ? Number(e.target.value) : null }))}>
                {!tab.needsDept && <option value="">Bütün bölümler</option>}
                {(depts.data ?? []).map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
              </select>
            )}
            <select className="input w-auto" value={f.year} onChange={(e) => setF((x) => ({ ...x, year: e.target.value }))} aria-label="Akademik yıl">
              <option value="all">Tüm yıllar</option>
              {yearOptions().map((y) => <option key={y} value={y}>{y} Akademik Yılı</option>)}
            </select>
            <SemesterSelect value={f.semester} onChange={(v) => setF((x) => ({ ...x, semester: v }))} />
          </div>
        )}
      </div>
      {tab.needsDept && dean && deptForTab === null ? (depts.isLoading ? <Spinner /> : <Alert kind="info">Fakültede tanımlı bölüm yok.</Alert>) : tab.render(eff)}
    </div>
  );
}

// ------------------------------------------------------------------ ortak parçalar

function useCenter<T>(path: string, f: Filters, extra: Record<string, string> = {}, enabled = true) {
  return useQuery({
    queryKey: ["report-center", path, f, extra],
    queryFn: () => api.get<T>(`/report-center/${path}?${qs(f, extra)}`),
    enabled,
    staleTime: 0,
  });
}

function Loading<T>({ q, children }: { q: { isLoading: boolean; error: unknown; data?: T }; children: (d: T) => ReactNode }) {
  if (q.isLoading) return <Spinner />;
  if (q.error) return <ErrorText error={q.error} />;
  return q.data ? <>{children(q.data)}</> : null;
}

const Empty = ({ children }: { children: ReactNode }) => <p className="card py-8 text-center text-sm text-stone-500">{children}</p>;
const termOf = (y: string, s: string) => `${y} ${semesterLabel[s as keyof typeof semesterLabel] ?? s}`;
const day = (iso: string | null) => (iso ? new Date(iso).toLocaleDateString("tr-TR") : "—");

// ------------------------------------------------------------------ gelen raporlar

/** Açılır satırın sağındaki kısa özet (terms verilirse dönem sayısı da yazılır). */
function InboxSummary({ items, terms }: { items: InboxItem[]; terms?: number }) {
  const exams = items.filter((i) => i.kind === "Exam").length;
  const rev = items.filter((i) => i.status === "RevisionRequested").length;
  return <>
    {terms !== undefined && <span>{terms} dönem</span>}
    <span>{exams} sınav raporu</span>
    <span>{items.length - exams} dönem değerlendirmesi</span>
    {rev > 0 && <span className="font-medium text-orange-700">{rev} revizyonda</span>}
  </>;
}

/** Bir dönemin (dekanda bir bölümün) gelen raporları; dönem ve bölüm başlıkta yazdığı için sütunlarda yok. */
function InboxTable({ rows, onRevise }: { rows: InboxItem[]; onRevise: (i: InboxItem) => void }) {
  const rank = (i: InboxItem) => i.kind === "Term" ? 9 : (["Vize", "Final", "Bütünleme"].indexOf(i.label) + 1 || 5);
  const sorted = [...rows].sort((a, b) => a.courseCode.localeCompare(b.courseCode) || rank(a) - rank(b) || a.label.localeCompare(b.label, "tr"));
  return (
    <div className="table-wrap">
      <table className="table table-fixed">
        <colgroup><col className="w-[25%]" /><col className="w-[13%]" /><col className="w-[17%]" /><col className="w-[16%]" /><col className="w-[13%]" /><col className="w-[16%]" /></colgroup>
        <thead><tr><th>Ders</th><th>Rapor</th><th>Öğretim elemanı</th><th>Durum</th><th>Gönderen</th><th /></tr></thead>
        <tbody>
          {sorted.map((i) => (
            <tr key={`${i.kind}-${i.examId ?? i.courseId}`}>
              <td><div className="font-medium text-stone-900">{i.courseName}</div><div className="font-mono text-xs text-stone-500">{i.courseCode}</div></td>
              <td>{i.label}</td>
              <td className="text-stone-600">{i.instructors}</td>
              <td>
                <ReportStatusBadge status={i.status} submittedAt={i.submittedAt} />
                {i.status === "RevisionRequested" && i.reviewNote && <div className="mt-1 text-xs text-orange-800" title={i.reviewNote}>{i.reviewNote.length > 80 ? i.reviewNote.slice(0, 80) + "…" : i.reviewNote}</div>}
              </td>
              <td className="text-xs text-stone-500">{i.submittedBy ?? "—"}</td>
              <td className="text-right">
                <div className="flex flex-wrap justify-end gap-1.5">
                  <Link className="btn-outline btn-sm" to={i.kind === "Exam" ? `/sinav/${i.examId}/rapor` : `/ders/${i.courseId}/donem`}>Aç</Link>
                  {i.canRequestRevision && <button className="btn-outline btn-sm whitespace-nowrap" onClick={() => onRevise(i)}>Revizyon iste</button>}
                </div>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function InboxTab({ f, dean }: { f: Filters; dean: boolean }) {
  const q = useCenter<Inbox>("inbox", f);
  const qc = useQueryClient();
  const toast = useToast();
  const [kind, setKind] = useState<"all" | "Exam" | "Term">("all");
  const [rev, setRev] = useState<InboxItem | null>(null);
  const [note, setNote] = useState("");
  const revise = useMutation({
    mutationFn: (it: InboxItem) => it.kind === "Exam"
      ? api.post(`/exams/${it.examId}/report/request-revision`, { note: note.trim() })
      : api.post(`/courses/${it.courseId}/term-report/request-revision`, { note: note.trim() }),
    onSuccess: async () => { setRev(null); setNote(""); await qc.invalidateQueries({ queryKey: ["report-center"] }); toast.success("Revizyon isteği öğretim elemanına iletildi."); },
    onError: (e) => toast.error(errorText(e)),
  });
  return (
    <Loading q={q}>{(d) => {
      const items = d.items.filter((i) => kind === "all" || i.kind === kind);
      return (
        <div className="space-y-3">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <div className="inline-flex rounded-lg border border-stone-200 bg-stone-50 p-0.5 text-xs">
              {([["all", "Hepsi"], ["Exam", "Sınav raporları"], ["Term", "Dönem değerlendirmeleri"]] as const).map(([k, t]) => (
                <button key={k} onClick={() => setKind(k)} className={`rounded-md px-2.5 py-1 font-medium ${kind === k ? "bg-white text-orange-700 shadow-sm" : "text-stone-500"}`}>{t}</button>
              ))}
            </div>
            <p className="text-xs text-stone-500">Gönderilmeyi bekleyen: {d.pendingExamReports} sınav raporu, {d.pendingTermReports} dönem değerlendirmesi. Taslak raporlar burada görünmez.</p>
          </div>
          {/* 14.12.2026: başkanda her dönem açılır bir satır; dekanda önce yalnızca bölüm adları, bölüm açılınca o bölümün dönem satırları */}
          {dean ? (
            <Accordion noun="bölümleri" emptyText="Bu süzgeçte gelen rapor yok."
              groups={Array.from(new Set(items.map((i) => i.departmentName))).sort((x, y) => x.localeCompare(y, "tr"))
                .map((dn) => ({ key: dn || "-", name: dn || "Bölümsüz", items: items.filter((i) => i.departmentName === dn) }))}
              title={(g) => g.name}
              summary={(g) => <InboxSummary items={g.items} terms={groupByTerm(g.items, (i) => i.academicYear, (i) => i.semester).length} />}>
              {(g) => (
                <TermAccordion groups={groupByTerm(g.items, (i) => i.academicYear, (i) => i.semester)} emptyText="Bu bölümde gelen rapor yok."
                  summary={(t) => <InboxSummary items={t.items} />}>
                  {(t) => <InboxTable rows={t.items} onRevise={(i) => { setNote(""); setRev(i); }} />}
                </TermAccordion>
              )}
            </Accordion>
          ) : (
            <TermAccordion groups={groupByTerm(items, (i) => i.academicYear, (i) => i.semester)} emptyText="Bu süzgeçte gelen rapor yok."
              summary={(g) => <InboxSummary items={g.items} />}>
              {(g) => <InboxTable rows={g.items} onRevise={(i) => { setNote(""); setRev(i); }} />}
            </TermAccordion>
          )}
          <Modal open={rev !== null} title="Revizyon iste" onClose={() => setRev(null)}
            footer={<>
              <button className="btn-outline" onClick={() => setRev(null)}>Vazgeç</button>
              <button className="btn-primary" disabled={!note.trim() || revise.isPending} onClick={() => rev && revise.mutate(rev)}>{revise.isPending ? "Gönderiliyor…" : "Revizyon iste"}</button>
            </>}>
            {rev && (
              <div className="space-y-2">
                <p className="text-sm text-stone-600">{rev.courseCode} {rev.courseName} · {rev.label}</p>
                <textarea className="input min-h-[7rem] w-full" maxLength={1000} autoFocus value={note} onChange={(e) => setNote(e.target.value)}
                  placeholder="Öğretim elemanından neyin düzeltilmesini istiyorsunuz?" />
                <div className="text-right text-xs text-stone-400">{note.length}/1000</div>
              </div>
            )}
          </Modal>
        </div>
      );
    }}</Loading>
  );
}

// ------------------------------------------------------------------ MÜDEK / akreditasyon

function ProgramTable({ rows, threshold }: { rows: AccProgramRow[]; threshold: number }) {
  return (
    <div className="table-wrap">
      <table className="table">
        <thead><tr><th>PÇ</th><th>Açıklama</th><th className="text-right">Başarım</th><th className="text-right">İlişkili DÖÇ</th><th className="text-right">Ders</th><th>Durum</th></tr></thead>
        <tbody>
          {rows.map((p) => (
            <tr key={p.no}>
              <td className="whitespace-nowrap font-medium">{p.code}</td>
              <td className="max-w-xl text-stone-700">{p.description}{p.courses.length > 0 && <div className="mt-0.5 text-[11px] text-stone-400">{p.courses.join(", ")}</div>}</td>
              <td className={`text-right tabular-nums ${p.belowThreshold ? "font-semibold text-red-600" : ""}`}>{pct(p.rate)}</td>
              <td className="text-right tabular-nums">{p.outcomeCount}</td>
              <td className="text-right tabular-nums">{p.courseCount}</td>
              <td>{p.rate === null ? <span className="badge bg-stone-100 text-stone-600">Ölçülmedi</span>
                : p.belowThreshold ? <span className="badge bg-red-100 text-red-800">Eşik (%{fmt(threshold, 0)}) altı</span>
                : <span className="badge bg-emerald-100 text-emerald-800">Ulaşıldı</span>}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function AccreditationTab({ f, dean }: { f: Filters; dean: boolean }) {
  const q = useCenter<Accreditation>("accreditation", f);
  const [open, setOpen] = useState<number | null>(null);
  return (
    <Loading q={q}>{(a) => (
      <div className="space-y-4">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <p className="text-xs text-stone-500">
            {a.departmentName} · PÇ başarımı, PÇ ile ilişkili bütün ders öğrenme çıktılarının (gönderilmiş sınav raporlarından) başarı ortalamasıdır.
            DÖÇ-PÇ ilişkisi Bologna ders ayrıntısındaki ilişki tablosundan alınır.
          </p>
          <FormatMenu label={dean ? "Özeti indir" : "Kanıt dosyasını indir"} urlFor={(ext) => `/report-center/accreditation.${ext}?${qs(f)}`}
            fileBase={`${a.departmentName.replace(/[^A-Za-z0-9]+/g, "_")}_Akreditasyon_Kanit_Dosyasi`} />
        </div>
        {!a.hasProgramOutcomes
          ? <Alert kind="warning">Bu bölümün program çıktıları (PÇ) henüz aktarılmadı. {dean ? "Dekanlık Yönetimi > Bölümler" : "Bölüm Yönetimi > Dersleri Güncelle"} bölümünden Bologna aktarımını yeniden çalıştırın; PÇ listesi ve DÖÇ-PÇ ilişkileri birlikte gelir.</Alert>
          : <ProgramTable rows={a.programs} threshold={a.threshold} />}
        {a.coursesWithoutMapping > 0 && <p className="text-xs text-amber-700">{a.coursesWithoutMapping} dersin DÖÇ-PÇ ilişkisi katalogda yok; bu derslerin çıktıları PÇ başarımına katılmadı.</p>}
        {!dean && (
          a.courses.length === 0 ? <Empty>Bu dönemde çıktı başarısı ölçülmüş (raporu gönderilmiş) ders yok.</Empty> : (
            <section>
              <h3 className="mb-2 text-sm font-semibold text-stone-800">Derslerin öğrenme çıktısı (DÖÇ) başarımı</h3>
              <div className="table-wrap">
                <table className="table">
                  <thead><tr><th>Ders</th><th>Dönem</th><th className="text-right">Çıktı</th><th className="text-right">Eşik altı</th><th className="text-right">Ortalama</th></tr></thead>
                  <tbody>
                    {a.courses.map((c) => {
                      const ok = c.outcomes.filter((o) => o.rate !== null && o.status === "Ok");
                      const avg = ok.length ? ok.reduce((s, o) => s + (o.rate ?? 0), 0) / ok.length : null;
                      const isOpen = open === c.courseId;
                      return (
                        <Fragment key={c.courseId}>
                          <tr className={`cursor-pointer ${isOpen ? "row-open" : ""}`} onClick={() => setOpen(isOpen ? null : c.courseId)}>
                            <td><span className="font-medium">{c.code}</span> {c.name}{c.mappingMissing && <span className="badge ml-2 bg-amber-100 text-amber-800">PÇ ilişkisi yok</span>}</td>
                            <td>{termOf(c.academicYear, c.semester)}</td>
                            <td className="text-right tabular-nums">{ok.length}</td>
                            <td className="text-right tabular-nums">{c.outcomes.filter((o) => o.belowThreshold).length}</td>
                            <td className="text-right tabular-nums">{pct(avg)}</td>
                          </tr>
                          {isOpen && (
                            <tr className="row-detail"><td colSpan={5}>
                              <table className="w-full text-sm">
                                <tbody>
                                  {c.outcomes.map((o) => (
                                    <tr key={o.code}>
                                      <td className="py-1 pr-3 font-medium">{o.code}</td>
                                      <td className="py-1 pr-3 text-stone-700">{o.description}</td>
                                      <td className={`py-1 pr-3 text-right tabular-nums ${o.belowThreshold ? "font-semibold text-red-600" : ""}`}>{o.status === "Ok" ? pct(o.rate) : o.status === "NotMeasured" ? "Ölçülmedi" : "Yetersiz veri"}</td>
                                      <td className="py-1 text-xs text-stone-500">{o.programOutcomes.length ? o.programOutcomes.map((n) => `PÇ ${n}`).join(", ") : "—"}</td>
                                    </tr>
                                  ))}
                                </tbody>
                              </table>
                            </td></tr>
                          )}
                        </Fragment>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            </section>
          )
        )}
      </div>
    )}</Loading>
  );
}

// ------------------------------------------------------------------ tutarlılık

function ConsistencyTab({ f }: { f: Filters }) {
  const q = useCenter<Consistency>("consistency", f);
  return (
    <Loading q={q}>{(c) => (
      <div className="space-y-6">
        <section>
          <h3 className="text-sm font-semibold text-stone-800">Aynı dersin şubeleri</h3>
          <p className="mb-2 text-xs text-stone-500">Aynı dönemde aynı kodla açılmış dersler. Ortalama farkı {c.sectionAverageSpread} puanı ya da geçme oranı farkı {c.sectionPassSpread} yüzde puanını aşarsa işaretlenir.</p>
          {c.sections.length === 0 ? <Empty>Bu dönemde birden çok şubesi olan ders yok.</Empty> : (
            <div className="table-wrap">
              <table className="table">
                <thead><tr><th>Ders</th><th>Öğretim elemanı</th><th className="text-right">Öğrenci</th><th className="text-right">Ortalama</th><th className="text-right">Geçme</th></tr></thead>
                <tbody>
                  {c.sections.map((g) => g.sections.map((s, i) => (
                    <tr key={s.courseId}>
                      {i === 0 && <td rowSpan={g.sections.length} className="align-top">
                        <div className="font-medium">{g.code} {g.name}</div>
                        <div className="text-xs text-stone-500">{termOf(g.academicYear, g.semester)}</div>
                        {g.inconsistent && <span className="badge mt-1 bg-red-100 text-red-800">Şubeler arası fark yüksek</span>}
                      </td>}
                      <td>{s.instructors || "—"}</td>
                      <td className="text-right tabular-nums">{s.termAvailable ? s.students : "—"}</td>
                      <td className="text-right tabular-nums">{s.termAvailable ? fmt(s.average) : <span className="text-xs text-stone-400">rapor gönderilmedi</span>}</td>
                      <td className="text-right tabular-nums">{s.termAvailable ? pct(s.passRate) : "—"}</td>
                    </tr>
                  )))}
                </tbody>
              </table>
            </div>
          )}
        </section>
        <section>
          <h3 className="text-sm font-semibold text-stone-800">Önceki dönemlere göre değişim</h3>
          <p className="mb-2 text-xs text-stone-500">Dönem değerlendirmesi gönderilmiş dönemlerin ortalaması. Son iki dönem arasındaki fark {c.trendChange} puanı aşarsa işaretlenir.</p>
          {c.trends.length === 0 ? <Empty>Karşılaştırılacak önceki dönem verisi yok.</Empty> : (
            <div className="table-wrap">
              <table className="table">
                <thead><tr><th>Ders</th><th>Dönemler (ortalama · geçme)</th><th className="text-right">Son değişim</th></tr></thead>
                <tbody>
                  {c.trends.map((t) => (
                    <tr key={t.code}>
                      <td><span className="font-medium">{t.code}</span> {t.name}</td>
                      <td className="text-xs text-stone-600">{t.points.map((p) => `${p.label}: ${p.average === null ? "—" : fmt(p.average)} · ${pct(p.passRate)}`).join("   |   ")}</td>
                      <td className={`text-right tabular-nums ${t.flag ? "font-semibold text-red-600" : ""}`}>{t.change === null ? "—" : `${t.change > 0 ? "+" : ""}${fmt(t.change, 1)}`}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </section>
      </div>
    )}</Loading>
  );
}

// ------------------------------------------------------------------ müfredat önerileri

function CurriculumTab({ f }: { f: Filters }) {
  const q = useCenter<Curriculum>("curriculum", f);
  return (
    <Loading q={q}>{(c) => (
      <div className="space-y-3">
        <p className="text-xs text-stone-500">Aynı dersin art arda iki ölçülmüş döneminde başarısı %{c.threshold}'nin altında kalan öğrenme çıktıları. Bütün yıllar taranır; yıl süzgeci bu sekmeyi etkilemez.</p>
        {c.items.length === 0 ? <Empty>Art arda iki dönem %{c.threshold} altında kalan çıktı yok.</Empty> : (
          <div className="table-wrap">
            <table className="table">
              <thead><tr><th>Ders</th><th>Çıktı</th><th className="text-right">Önceki dönem</th><th className="text-right">Son dönem</th><th>Öneri</th></tr></thead>
              <tbody>
                {c.items.map((i) => (
                  <tr key={`${i.courseCode}-${i.outcomeCode}`}>
                    <td className="whitespace-nowrap"><span className="font-medium">{i.courseCode}</span> {i.courseName}</td>
                    <td><span className="font-medium">{i.outcomeCode}</span> <span className="text-stone-600">{i.description}</span></td>
                    <td className="whitespace-nowrap text-right tabular-nums text-red-600">{pct(i.firstRate)}<div className="text-[11px] text-stone-400">{i.firstTerm}</div></td>
                    <td className="whitespace-nowrap text-right tabular-nums text-red-600">{pct(i.secondRate)}<div className="text-[11px] text-stone-400">{i.secondTerm}</div></td>
                    <td className="max-w-sm text-xs text-stone-600">{i.suggestion}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    )}</Loading>
  );
}

// ------------------------------------------------------------------ uyarılar

function AlertsTab({ f, dean }: { f: Filters; dean: boolean }) {
  const q = useCenter<Alerts>("alerts", f);
  return (
    <Loading q={q}>{(a) => a.items.length === 0 ? <Empty>Gönderilmiş raporlarda kritik anomali yok.</Empty> : (
      <div className="table-wrap">
        <table className="table">
          <thead><tr><th>Düzey</th><th>Ders</th>{dean && <th>Bölüm</th>}<th>Rapor</th><th>Uyarı</th><th /></tr></thead>
          <tbody>
            {a.items.map((x, i) => (
              <tr key={i}>
                <td><span className={`badge ${x.level === "Kritik" ? "bg-red-100 text-red-800" : "bg-amber-100 text-amber-800"}`}>{x.level}</span></td>
                <td className="whitespace-nowrap"><span className="font-medium">{x.courseCode}</span> {x.courseName}</td>
                {dean && <td className="text-stone-600">{x.departmentName}</td>}
                <td>{x.label}</td>
                <td className="text-stone-700">{x.message}</td>
                <td className="text-right"><Link className="btn-outline btn-sm" to={x.examId ? `/sinav/${x.examId}/rapor` : `/ders/${x.courseId}/donem`}>Aç</Link></td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    )}</Loading>
  );
}

// ------------------------------------------------------------------ dekan: bölüm karşılaştırma

function CompareTab({ f }: { f: Filters }) {
  const q = useCenter<FacultyCompare>("faculty-compare", { ...f, departmentId: null });
  return (
    <Loading q={q}>{(c) => {
      const bars = c.departments.map((d) => ({ name: d.departmentName, gno: d.gno ?? 0, ff: d.failRate ?? 0, pc: d.programOutcomeAverage ?? 0 }));
      const trend = c.trendLabels.map((label, i) => {
        const row: Record<string, string | number | null> = { label };
        c.trends.forEach((t) => { row[t.departmentName] = t.points[i]?.average ?? null; });
        return row;
      });
      return (
        <div className="space-y-5">
          {c.departments.length === 0 ? <Empty>Fakültede bölüm yok.</Empty> : (
            <>
              <div className="grid gap-4 lg:grid-cols-2">
                <section className="card p-5">
                  <h3 className="text-sm font-semibold text-stone-800">Ortalama GNO katkısı (4'lük)</h3>
                  <p className="text-xs text-stone-500">Dönem değerlendirmesi gönderilmiş derslerdeki harf notu katsayılarının öğrenci ağırlıklı ortalaması</p>
                  <div className="mt-3 h-56">
                    <ResponsiveContainer width="100%" height="100%">
                      <BarChart data={bars} margin={{ top: 16, right: 4, left: -20, bottom: 0 }}>
                        <CartesianGrid vertical={false} stroke={GRID} />
                        <XAxis dataKey="name" tick={{ ...AXIS, fontSize: 10 }} interval={0} axisLine={{ stroke: "#e7e5e4" }} tickLine={false} />
                        <YAxis domain={[0, 4]} tick={AXIS} axisLine={false} tickLine={false} />
                        <ReTooltip contentStyle={TIP} formatter={(v: number) => [fmt(v, 2), "GNO"]} />
                        <Bar dataKey="gno" fill="#f97316" radius={[4, 4, 0, 0]} maxBarSize={44} isAnimationActive={false}
                          label={{ position: "top", fontSize: 10, fill: "#57534e", formatter: (v: number) => (v ? fmt(v, 2) : "") }} />
                      </BarChart>
                    </ResponsiveContainer>
                  </div>
                </section>
                <section className="card p-5">
                  <h3 className="text-sm font-semibold text-stone-800">FF (kalma) oranı</h3>
                  <p className="text-xs text-stone-500">Harf notu verilen öğrenciler içinde katsayısı 0 olan harf alanların oranı</p>
                  <div className="mt-3 h-56">
                    <ResponsiveContainer width="100%" height="100%">
                      <BarChart data={bars} margin={{ top: 16, right: 4, left: -20, bottom: 0 }}>
                        <CartesianGrid vertical={false} stroke={GRID} />
                        <XAxis dataKey="name" tick={{ ...AXIS, fontSize: 10 }} interval={0} axisLine={{ stroke: "#e7e5e4" }} tickLine={false} />
                        <YAxis domain={[0, 100]} tick={AXIS} axisLine={false} tickLine={false} />
                        <ReTooltip contentStyle={TIP} formatter={(v: number) => [`%${fmt(v, 1)}`, "FF oranı"]} />
                        <Bar dataKey="ff" fill="#dc2626" radius={[4, 4, 0, 0]} maxBarSize={44} isAnimationActive={false}
                          label={{ position: "top", fontSize: 10, fill: "#57534e", formatter: (v: number) => (v ? `%${fmt(v, 0)}` : "") }} />
                      </BarChart>
                    </ResponsiveContainer>
                  </div>
                </section>
              </div>
              <section className="card p-5">
                <h3 className="text-sm font-semibold text-stone-800">GNO eğilimi (son dört akademik yıl)</h3>
                <div className="mt-3 h-64">
                  <ResponsiveContainer width="100%" height="100%">
                    <LineChart data={trend} margin={{ top: 10, right: 16, left: -20, bottom: 0 }}>
                      <CartesianGrid vertical={false} stroke={GRID} />
                      <XAxis dataKey="label" tick={AXIS} axisLine={{ stroke: "#e7e5e4" }} tickLine={false} />
                      <YAxis domain={[0, 4]} tick={AXIS} axisLine={false} tickLine={false} />
                      <ReTooltip contentStyle={TIP} formatter={(v: number) => fmt(v, 2)} />
                      <Legend wrapperStyle={{ fontSize: 11 }} />
                      {c.trends.map((t, i) => <Line key={t.departmentId} type="monotone" dataKey={t.departmentName} stroke={SERIES[i % SERIES.length]} strokeWidth={2} connectNulls dot={{ r: 3 }} isAnimationActive={false} />)}
                    </LineChart>
                  </ResponsiveContainer>
                </div>
              </section>
              <div className="table-wrap">
                <table className="table">
                  <thead><tr>
                    <th>Bölüm</th><th className="text-right">Ders</th><th className="text-right">Öğrenci</th><th className="text-right">GNO</th><th className="text-right">FF oranı</th>
                    <th className="text-right">Geçme</th><th className="text-right">Ortalama</th><th className="text-right">PÇ başarım ort.</th><th className="text-right">Eşik altı PÇ</th>
                  </tr></thead>
                  <tbody>
                    {c.departments.map((d) => (
                      <tr key={d.departmentId}>
                        <td className="font-medium">{d.departmentName}</td>
                        <td className="text-right tabular-nums">{d.courses}</td>
                        <td className="text-right tabular-nums">{d.students}</td>
                        <td className="text-right tabular-nums">{d.gno === null ? "—" : fmt(d.gno, 2)}</td>
                        <td className="text-right tabular-nums">{pct(d.failRate)}</td>
                        <td className="text-right tabular-nums">{pct(d.passRate)}</td>
                        <td className="text-right tabular-nums">{fmt(d.average)}</td>
                        <td className="text-right tabular-nums">{pct(d.programOutcomeAverage)}</td>
                        <td className={`text-right tabular-nums ${d.programOutcomesBelow > 0 ? "font-semibold text-red-600" : ""}`}>{d.programOutcomesBelow}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <p className="text-xs text-stone-500">Yalnızca dönem değerlendirmesi raporu gönderilmiş dersler hesaba katılır. GNO burada derslerin harf notu katsayılarından hesaplanan dönem ortalamasıdır; öğrencilerin transkript GNO'su değildir.</p>
            </>
          )}
        </div>
      );
    }}</Loading>
  );
}

// ------------------------------------------------------------------ dekan: darboğaz dersler

function BottleneckTab({ f }: { f: Filters }) {
  const [threshold, setThreshold] = useState(60);
  const [applied, setApplied] = useState(60);
  const q = useCenter<Bottlenecks>("bottlenecks", f, { threshold: String(applied) });
  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-end gap-2">
        <label className="text-sm text-stone-600">Kalma oranı eşiği (%)
          <input type="number" min={0} max={100} className="input ml-2 w-20 text-center" value={threshold} onChange={(e) => setThreshold(Number(e.target.value))} />
        </label>
        <button className="btn-outline btn-sm" disabled={threshold === applied || threshold < 0 || threshold > 100} onClick={() => setApplied(threshold)}>Uygula</button>
      </div>
      <Loading q={q}>{(b) => b.items.length === 0 ? <Empty>Kalma oranı %{b.threshold}'ı aşan ders yok.</Empty> : (
        <>
          <section className="card p-5">
            <div className="h-64">
              <ResponsiveContainer width="100%" height="100%">
                <BarChart data={b.items.slice(0, 15).map((x) => ({ name: x.code, ff: x.failRate ?? 0 }))} margin={{ top: 16, right: 4, left: -20, bottom: 0 }}>
                  <CartesianGrid vertical={false} stroke={GRID} />
                  <XAxis dataKey="name" tick={{ ...AXIS, fontSize: 10 }} interval={0} axisLine={{ stroke: "#e7e5e4" }} tickLine={false} />
                  <YAxis domain={[0, 100]} tick={AXIS} axisLine={false} tickLine={false} />
                  <ReferenceLine y={b.threshold} stroke="#a8a29e" strokeDasharray="4 4" />
                  <ReTooltip contentStyle={TIP} formatter={(v: number) => [`%${fmt(v, 1)}`, "Kalma oranı"]} />
                  <Bar dataKey="ff" fill="#dc2626" radius={[4, 4, 0, 0]} maxBarSize={36} isAnimationActive={false} />
                </BarChart>
              </ResponsiveContainer>
            </div>
          </section>
          <div className="table-wrap">
            <table className="table">
              <thead><tr><th>Ders</th><th>Bölüm</th><th>Öğretim elemanı</th><th>Dönem</th><th className="text-right">Öğrenci</th><th className="text-right">Ortalama</th><th className="text-right">Kalma oranı</th><th /></tr></thead>
              <tbody>
                {b.items.map((x) => (
                  <tr key={x.courseId}>
                    <td className="whitespace-nowrap"><span className="font-medium">{x.code}</span> {x.name}</td>
                    <td className="text-stone-600">{x.departmentName}</td>
                    <td className="text-stone-600">{x.instructors}</td>
                    <td>{termOf(x.academicYear, x.semester)}</td>
                    <td className="text-right tabular-nums">{x.students}</td>
                    <td className="text-right tabular-nums">{fmt(x.average)}</td>
                    <td className="text-right font-semibold tabular-nums text-red-600">{pct(x.failRate)}</td>
                    <td className="text-right"><Link className="btn-outline btn-sm" to={`/ders/${x.courseId}/donem`}>Aç</Link></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}</Loading>
    </div>
  );
}

// ------------------------------------------------------------------ dekan: süreç ve takvim uyumu

const TIMELINESS: Record<string, string> = {
  "Zamanında": "bg-emerald-100 text-emerald-800", "Geç": "bg-amber-100 text-amber-800",
  "Gönderilmedi": "bg-red-100 text-red-800", "Bekliyor": "bg-stone-100 text-stone-600",
};

function KpiTab({ f }: { f: Filters }) {
  const q = useCenter<Kpi>("kpi", f);
  const [open, setOpen] = useState<number | null>(null);
  return (
    <Loading q={q}>{(k) => (
      <div className="space-y-3">
        <p className="text-xs text-stone-500">Zamanında: dönem değerlendirmesi raporu, dönem kapanmadan önce gönderildi. Geç: kapanıştan sonra gönderildi. Gönderilmedi: dönem kapandı, rapor yok. Bekliyor: dönem açık, rapor henüz yok.</p>
        <div className="table-wrap">
          <table className="table">
            <thead><tr>
              <th>Bölüm</th><th className="text-right">Ders</th><th className="text-right">Sınav raporu (gönderilen / toplam)</th><th className="text-right">Dönem raporu</th>
              <th className="text-right">Zamanında</th><th className="text-right">Geç</th><th className="text-right">Gönderilmedi</th><th className="text-right">Tamamlanma</th><th>Dönem kapanışı</th>
            </tr></thead>
            <tbody>
              {k.departments.map((d) => {
                const isOpen = open === d.departmentId;
                return (
                  <Fragment key={d.departmentId}>
                    <tr className={`cursor-pointer ${isOpen ? "row-open" : ""}`} onClick={() => setOpen(isOpen ? null : d.departmentId)}>
                      <td className="font-medium">{d.departmentName}</td>
                      <td className="text-right tabular-nums">{d.courses}</td>
                      <td className="text-right tabular-nums">{d.examReportsSent} / {d.exams}</td>
                      <td className="text-right tabular-nums">{d.termReportsSent}</td>
                      <td className="text-right tabular-nums">{d.onTime}</td>
                      <td className="text-right tabular-nums">{d.late}</td>
                      <td className="text-right tabular-nums">{d.missing}</td>
                      <td className="text-right tabular-nums">
                        <div className="ml-auto flex w-28 items-center gap-2">
                          <div className="h-1.5 flex-1 rounded-full bg-stone-200"><div className="h-1.5 rounded-full bg-orange-500" style={{ width: `${Math.min(100, d.completionRate)}%` }} /></div>
                          <span>%{fmt(d.completionRate, 0)}</span>
                        </div>
                      </td>
                      <td>{day(d.closedAt)}</td>
                    </tr>
                    {isOpen && (
                      <tr className="row-detail"><td colSpan={9}>
                        {d.items.length === 0 ? <p className="py-2 text-sm text-stone-500">Bu dönemde ders yok.</p> : (
                          <table className="w-full text-sm">
                            <tbody>
                              {d.items.map((c) => (
                                <tr key={c.courseId}>
                                  <td className="py-1 pr-3"><span className="font-medium">{c.code}</span> {c.name}</td>
                                  <td className="py-1 pr-3 text-stone-600">{c.instructors}</td>
                                  <td className="py-1 pr-3 text-right tabular-nums">{c.examReportsSent} / {c.exams} sınav</td>
                                  <td className="py-1 pr-3"><ReportStatusBadge status={c.termStatus} submittedAt={c.termSubmittedAt} /></td>
                                  <td className="py-1"><span className={`badge ${TIMELINESS[c.timeliness]}`}>{c.timeliness}</span></td>
                                </tr>
                              ))}
                            </tbody>
                          </table>
                        )}
                      </td></tr>
                    )}
                  </Fragment>
                );
              })}
            </tbody>
          </table>
        </div>
      </div>
    )}</Loading>
  );
}

// ------------------------------------------------------------------ dışa açılan merkezler

/** Bölüm başkanı: gelen raporlar, ders ve dönem karşılaştırması, MÜDEK kanıt dosyası, tutarlılık, müfredat önerileri, uyarılar. */
export function HeadReportCenter({ comparison }: { comparison: ReactNode }) {
  return (
    <Center dean={false} storageKey="sd_head_report_tab" tabs={[
      { id: "gelen", title: "Gelen raporlar", render: (f) => <InboxTab f={f} dean={false} /> },
      { id: "karsilastirma", title: "Ders ve dönem karşılaştırması", ownFilters: true, render: () => comparison },
      { id: "mudek", title: "MÜDEK kanıt dosyası", render: (f) => <AccreditationTab f={f} dean={false} /> },
      { id: "tutarlilik", title: "Tutarlılık", render: (f) => <ConsistencyTab f={f} /> },
      { id: "mufredat", title: "Müfredat önerileri", render: (f) => <CurriculumTab f={f} /> },
      { id: "uyarilar", title: "Uyarılar", render: (f) => <AlertsTab f={f} dean={false} /> },
    ]} />
  );
}

/** Dekanlık: gelen raporlar, bölüm karşılaştırma, akreditasyon özeti, darboğaz dersler, süreç takvimi, uyarılar, fakülte raporu. */
export function DeanReportCenter({ facultyReport }: { facultyReport: ReactNode }) {
  return (
    <Center dean storageKey="sd_dean_report_tab" tabs={[
      { id: "gelen", title: "Gelen raporlar", render: (f) => <InboxTab f={f} dean /> },
      { id: "karsilastirma", title: "Bölüm karşılaştırma", noDept: true, render: (f) => <CompareTab f={f} /> },
      { id: "pc", title: "PÇ özeti", needsDept: true, render: (f) => <AccreditationTab f={f} dean /> },
      { id: "darbogaz", title: "Darboğaz dersler", render: (f) => <BottleneckTab f={f} /> },
      { id: "takvim", title: "Süreç takvimi", render: (f) => <KpiTab f={f} /> },
      { id: "uyarilar", title: "Uyarılar", render: (f) => <AlertsTab f={f} dean /> },
      { id: "fakulte", title: "Fakülte raporu", ownFilters: true, render: () => facultyReport },
    ]} />
  );
}
