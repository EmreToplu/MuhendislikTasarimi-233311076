import { useState } from "react";
import { usePageTour } from "../components/Tour";
import { Link, Navigate, useNavigate, useParams } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../api/client";
import type { Course, Exam, ExamMethod, ExamSummary, ExamType } from "../api/types";
import { Alert, ErrorText, FileDrop, Modal, PageHeader, Spinner } from "../components/ui";
import { CourseFormModal } from "../components/CourseFormModal";
import { OutcomesModal } from "../components/OutcomesModal";
import { AssistantsModal } from "../components/AssistantsModal"; // [ROLLER]
import { errorText, useConfirm, useToast } from "../components/feedback";
import { ReportStatusBadge, TermFlowPanel, shortNote, useTermFlow } from "../components/ReportFlow"; // [RAPOR]
import { clearDraft } from "./exam/draft";
import { COMPONENT_TYPES, HEAD_REPORTS_PATH, examName, examTypeLabel, fmt, homePath, isDeanRole, methodLabel, semesterLabel } from "../lib/labels";
import { useAuth } from "../auth/AuthContext";

/**
 * Ders sayfası: Vize, Final, Bütünleme kartları ve Dönem Değerlendirme. Her sınav kartına bileşen (proje, ödev, uygulama,
 * kısa sınav) eklenebilir; bileşen o sınavın notunun belirlenen yüzdesini oluşturur ve kartta listelenir. Sınavın 4. adımında
 * eklenen proje notları da kartta bileşen olarak görünür.
 */
const MAIN_TYPES: ExamType[] = ["Vize", "Final", "Butunleme"];
const MAX_TOTAL = 99; // sunucuyla aynı: bileşenlerin toplamı en fazla %99

const componentsOf = (c: Course, parent: ExamType) =>
  c.exams.filter((e) => e.parentType === parent).sort((a, b) => COMPONENT_TYPES.indexOf(a.type) - COMPONENT_TYPES.indexOf(b.type) || (a.sequence ?? 0) - (b.sequence ?? 0));
const usedWeight = (c: Course, parent: ExamType, exceptId?: number) =>
  componentsOf(c, parent).filter((e) => e.id !== exceptId).reduce((n, e) => n + (e.parentWeight ?? 0), 0);

export default function CoursePage() {
  usePageTour("ders");
  const { courseId } = useParams();
  const { user } = useAuth();
  const [startType, setStartType] = useState<ExamType | null>(null);   // ana sınav için yeni giriş (yöntem seçimi)
  const [compFor, setCompFor] = useState<ExamType | null>(null);       // bu sınava bileşen ekle
  const [infoOpen, setInfoOpen] = useState(false);
  const [outcomesOpen, setOutcomesOpen] = useState(false);
  const [assistantsOpen, setAssistantsOpen] = useState(false); // [ROLLER]

  const course = useQuery({ queryKey: ["course", courseId], queryFn: () => api.get<Course>(`/courses/${courseId}`) });

  if (course.isLoading) return <Spinner />;
  if (course.error) return <ErrorText error={course.error} />;
  const c = course.data!;
  // [ROLLER] Bölüm başkanı başkasının ders sayfasını açamaz (sunucu da sınav listesini vermez); raporlara yönlendirilir
  if (user?.role === "DepartmentHead" && c.canWrite === false) return <Navigate to={HEAD_REPORTS_PATH} replace />;
  // [ROLLER] yazma: sorumlu/asistan; sorumlu: ders bilgisi; diğerleri (bölüm başkanı, dekanlık) salt-okuma
  const canWrite = c.canWrite ?? true;
  const isResponsible = c.isResponsible ?? true;
  const backTo = canWrite ? "/panel" : homePath(user?.role);

  const loose = c.exams.filter((e) => COMPONENT_TYPES.includes(e.type) && !e.parentType);   // eski sürümden kalan bağımsız bileşenler

  return (
    <div>
      <Link to={backTo} className="no-print inline-flex items-center gap-1 text-sm text-stone-500 hover:text-stone-900"><span aria-hidden>←</span> {canWrite ? "Ders Panosu" : isDeanRole(user?.role) ? "Dekanlık Yönetimi" : "Bölüm Yönetimi"}</Link>
      <PageHeader
        title={<>{c.code} · {c.name}</>}
        subtitle={[`${c.academicYear} ${semesterLabel[c.semester]} dönemi`, c.department, c.educationType, c.classLevel && (/^\d$/.test(c.classLevel) ? `${c.classLevel}. sınıf` : c.classLevel), `Öğretim elemanı: ${c.instructors.join(", ")}`].filter(Boolean).join(" · ")}
        actions={
          <>
            {isResponsible && <button className="btn-outline" onClick={() => setInfoOpen(true)}>Ders bilgileri</button>}
            {isResponsible && (
              <button className="btn-outline" onClick={() => setAssistantsOpen(true)}>
                <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4 text-orange-600" aria-hidden>
                  <path d="M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM22 21v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75" />
                </svg>
                Asistanlar
              </button>
            )}
            {canWrite && <button className="btn-outline" onClick={() => setOutcomesOpen(true)}>
              <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4 text-orange-600" aria-hidden>
                <path d="M9 6h11M9 12h11M9 18h11M4 6l1 1 2-2M4 12l1 1 2-2M4 18l1 1 2-2" />
              </svg>
              Öğrenim çıktıları
            </button>}
            {canWrite && <Link to={`/ders/${c.id}/iyilestirme`} className="btn-outline">Sürekli iyileştirme</Link>}
          </>
        }
      />
      {c.myRole === "Assistant" && (
        <div className="mb-6"><Alert kind="info">Bu derse <b>asistan</b> olarak atandınız: sınav ve rapor işlemlerini yapabilirsiniz.</Alert></div>
      )}
      {c.termClosed && (
        <div className="mb-6"><Alert kind="info">Bu dersin dönemi kapalı; değişiklik için bölüm başkanından dönemi açtırın.</Alert></div>
      )}
      {!canWrite && (
        <div className="mb-6"><Alert kind="info">Bu ders <b>salt-okuma</b> olarak görüntüleniyor. Sınav girişi ve not işlemlerini yalnızca dersin sorumlu ya da asistan yapabilir.</Alert></div>
      )}
      {canWrite && !c.department && (
        <div className="mb-6">
          <Alert kind="info">
            Sınav analiz raporunun (Excel) başlığı için bölüm, öğretim türü ve sınıf bilgilerini tamamlayın.{" "}
            <button className="font-semibold underline underline-offset-2" onClick={() => setInfoOpen(true)}>Şimdi tamamla</button>
          </Alert>
        </div>
      )}
      {isResponsible && <CourseFormModal open={infoOpen} onClose={() => setInfoOpen(false)} year={c.academicYear} course={c} />}
      {canWrite && <OutcomesModal courseId={c.id} open={outcomesOpen} onClose={() => setOutcomesOpen(false)} />}
      {isResponsible && <AssistantsModal courseId={c.id} canManage={isResponsible} open={assistantsOpen} onClose={() => setAssistantsOpen(false)} />}

      <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-4">
        {MAIN_TYPES.map((t) => (
          <MainExamCard key={t} course={c} type={t} readOnly={!canWrite} canSubmit={isResponsible}
            onCreateMain={() => setStartType(t)} onAddComponent={() => setCompFor(t)} />
        ))}
        <TermCard course={c} />
      </div>

      {loose.length > 0 && (
        <section className="mt-6">
          <h2 className="text-base">Sınava bağlı olmayan bileşenler</h2>
          <p className="text-sm text-stone-500">Önceki sürümde eklenen bileşenler; dönem hesabında eski değerlendirme planıyla kullanılır.</p>
          <div className="card mt-3 divide-y divide-stone-100 p-0">
            {loose.map((e) => <ComponentRow key={e.id} course={c} exam={e} readOnly={!canWrite} />)}
          </div>
        </section>
      )}

      {startType && <StartExamModal courseId={c.id} type={startType} onClose={() => setStartType(null)} />}
      {compFor && <ComponentModal course={c} parent={compFor} onClose={() => setCompFor(null)} />}
    </div>
  );
}

// ------------------------------------------------------------------ kartlar

function statusOf(e?: ExamSummary) {
  if (!e) return { text: "Oluşturulmadı", cls: "bg-stone-100 text-stone-600", dot: "bg-stone-300" };
  if (e.isCompleted) return { text: "Tamamlandı", cls: "bg-emerald-100 text-emerald-800", dot: "bg-emerald-500" };
  return { text: `Adım ${Math.min(e.completedStep + 1, 5)}/5`, cls: "bg-amber-100 text-amber-800", dot: "bg-amber-400" };
}

/** Girişi sıfırlama (yalnızca tamamlanmamış giriş). */
function useReset(label: string) {
  const qc = useQueryClient();
  const confirm = useConfirm();
  const toast = useToast();
  const reset = useMutation({
    mutationFn: (id: number) => api.del(`/exams/${id}`),
    onSuccess: async (_r, id) => {
      ["answer-key", "matching", "grades"].forEach((k) => clearDraft(`${id}:${k}`));
      qc.removeQueries({ queryKey: ["exam", String(id)] });
      await qc.invalidateQueries({ queryKey: ["course"] });
      toast.success(`${label} silindi.`);
    },
    onError: (e) => toast.error(errorText(e)),
  });
  const ask = async (id: number) => {
    const ok = await confirm({
      title: `${label} silinsin mi?`,
      message: "Bu girişte yüklenen dosyalar ve yapılan tüm işlemler silinir.",
      confirmText: "Sil",
      tone: "danger",
    });
    if (ok) reset.mutate(id);
  };
  return { ask, pending: reset.isPending };
}

/** Sınav kartı (Vize / Final / Bütünleme): sınavın kendisi, bağlı bileşenler ve 4. adımdaki proje notları. */
function MainExamCard({ course, type, readOnly, canSubmit, onCreateMain, onAddComponent }: {
  course: Course; type: ExamType; readOnly: boolean; canSubmit: boolean; onCreateMain: () => void; onAddComponent: () => void;
}) {
  const navigate = useNavigate();
  const qc = useQueryClient();
  const toast = useToast();
  const confirm = useConfirm();
  // [RAPOR] kart rozeti + "Raporu gönder": vize, final, bütünleme raporları ayrı ayrı gönderilir
  const send = useMutation({
    mutationFn: (id: number) => api.post(`/exams/${id}/report/submit`, {}),
    onSuccess: async () => {
      await qc.invalidateQueries({ queryKey: ["course"] });
      await qc.invalidateQueries({ queryKey: ["term-flow"] });
      toast.success(`${examTypeLabel[type]} raporu bölüm başkanlığına gönderildi.`);
    },
    onError: (e) => toast.error(errorText(e)),
  });
  const exam = course.exams.find((e) => e.type === type && !e.parentType);
  const comps = componentsOf(course, type);
  const projects = exam?.projects ?? [];
  const compTotal = comps.reduce((n, e) => n + (e.parentWeight ?? 0), 0);
  const reset = useReset(`${examTypeLabel[type]} girişi`);
  const status = !exam
    ? { text: "Henüz girilmedi", cls: "bg-stone-100 text-stone-600" }
    : exam.isCompleted
      ? { text: "Tamamlandı", cls: "bg-emerald-100 text-emerald-800" }
      : { text: `Devam ediyor · Adım ${Math.min(exam.completedStep + 1, 5)}/5`, cls: "bg-amber-100 text-amber-800" };

  return (
    <div data-tour="sinav-kart" className="card flex flex-col p-5">
      <div className="flex items-center justify-between gap-2">
        <h2 className="text-xl">{examTypeLabel[type]}</h2>
        <div className="flex flex-wrap items-center justify-end gap-1">
          <span className={`badge ${status.cls}`}>{status.text}</span>
          {exam?.isCompleted && <ReportStatusBadge status={exam.reportStatus} submittedAt={exam.reportSubmittedAt} />}
        </div>
      </div>
      <div className="mt-3 space-y-1 text-sm text-stone-600">
        {exam ? (
          <>
            <p>{methodLabel[exam.method]} · {exam.studentCount} öğrenci</p>
            {exam.average !== null && <p>Sınıf ortalaması: <b className="text-brand-dark">{fmt(exam.average)}</b></p>}
            {exam.reportStatus === "RevisionRequested" && exam.reportReviewNote && (
              <p className="rounded-lg bg-orange-50 px-2 py-1 text-xs text-orange-900" title={exam.reportReviewNote}>Revizyon notu: {shortNote(exam.reportReviewNote)}</p>
            )}
            {readOnly && exam.isCompleted && exam.reportStatus === "Draft" && <p className="text-xs text-stone-500">Rapor henüz bölüm başkanlığına gönderilmedi.</p>}
          </>
        ) : (
          <p>{readOnly ? "Bu sınav için henüz giriş yapılmadı." : "Sınav sonuçlarını girmek için yeni giriş başlatın."}</p>
        )}
      </div>

      {(comps.length > 0 || projects.length > 0) && (
        <div className="mt-4">
          <div className="mb-1.5 text-xs font-semibold uppercase tracking-wide text-stone-400">Bileşenler</div>
          <div className="divide-y divide-stone-100 rounded-xl border border-stone-200">
            {projects.map((p, i) => (
              <ProjectComponentRow key={p.id ?? `p${i}`} course={course} exam={exam!} p={p} readOnly={readOnly} />
            ))}
            {comps.map((e) => <ComponentRow key={e.id} course={course} exam={e} readOnly={readOnly} />)}
          </div>
          {comps.length > 0 && (
            <p className="mt-1.5 text-xs text-stone-500">
              {examTypeLabel[type]} notu: sınav %{fmt(100 - compTotal, 0)}{comps.map((e) => <span key={e.id}> + {examName(e)} %{fmt(e.parentWeight ?? 0, 0)}</span>)}
            </p>
          )}
        </div>
      )}

      <div className="mt-4 flex flex-1 flex-col justify-end gap-2">
        {!exam && !readOnly && <button className="btn-gold" onClick={onCreateMain}>+ Yeni sınav girişi</button>}
        {exam && !readOnly && (
          <button className="btn-outline" onClick={() => navigate(`/sinav/${exam.id}`)}>{exam.isCompleted ? "Sınavı düzenle" : "Girişe devam et"}</button>
        )}
        {exam?.isCompleted && !(readOnly && exam.reportStatus === "Draft") && <button data-tour="sinav-analiz" className="btn-primary" onClick={() => navigate(`/sinav/${exam.id}/rapor`)}>Analiz</button>}
        {exam?.isCompleted && canSubmit && !readOnly && exam.reportStatus !== "Submitted" && (
          <button className="btn-outline" disabled={send.isPending}
            onClick={async () => {
              const ok = await confirm({
                title: `${examTypeLabel[type]} raporu gönderilsin mi?`,
                message: "Rapor bölüm başkanlığına ve dekanlığa gönderilecek. Gönderdikten sonra yapılan değişiklikler raporu taslağa döndürür.",
                confirmText: "Gönder",
              });
              if (ok) send.mutate(exam.id);
            }}>
            {send.isPending ? "Gönderiliyor…" : exam.reportStatus === "RevisionRequested" ? "Düzeltip yeniden gönder" : "Raporu gönder"}
          </button>
        )}
        {exam && !exam.isCompleted && !readOnly && (
          <button className="btn-danger" disabled={reset.pending} onClick={() => reset.ask(exam.id)}>{reset.pending ? "Sıfırlanıyor…" : "Girişi sıfırla"}</button>
        )}
        {!readOnly && (
          <button data-tour="bilesen-ekle" className="rounded-lg py-1.5 text-sm font-medium text-orange-700 hover:bg-orange-50" onClick={onAddComponent}>+ Bileşen ekle</button>
        )}
      </div>
    </div>
  );
}

/** Kartın bileşen listesindeki not bileşeni (proje, ödev, uygulama, kısa sınav notu). */
function ProjectComponentRow({ course, exam, p, readOnly }: { course: Course; exam: ExamSummary; p: NonNullable<ExamSummary["projects"]>[number]; readOnly: boolean }) {
  const qc = useQueryClient();
  const toast = useToast();
  const confirm = useConfirm();
  const kind = p.kind ?? "Proje";
  const del = useMutation({
    mutationFn: () => api.del(`/exams/${exam.id}/projects/${p.id}`),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ["course", String(course.id)] }); qc.invalidateQueries({ queryKey: ["grades", exam.id] }); toast.success(`${p.name} silindi.`); },
    onError: (e) => toast.error(errorText(e)),
  });
  const ask = async () => {
    if (await confirm({ title: "Bileşen silinsin mi?", message: `"${p.name}" ve yüklenen notları silinecek.`, confirmText: "Sil", tone: "danger" })) del.mutate();
  };
  return (
    <div className="flex items-center gap-2 px-3 py-2">
      <div className="min-w-0 flex-1">
        <div className="flex flex-wrap items-center gap-x-2 gap-y-0.5">
          <span className="break-words text-sm font-medium text-stone-900">{p.name}</span>
          <span className={`rounded-full px-2 py-0.5 text-[11px] font-medium ring-1 ${COMP_CHIPS[kind] ?? COMP_CHIPS.Proje}`}>{examTypeLabel[kind]}</span>
        </div>
        <div className="text-xs text-stone-500">
          {p.mode === "Include" ? "Sınava dahil" : "Sınava ek olarak"} · etkisi {fmt(p.weight, 0)} puan{p.scoreCount ? ` · ${p.scoreCount} öğrenci` : ""}
        </div>
      </div>
      {!readOnly && p.id && !exam.isCompleted && (
        <button className="rounded-lg p-1.5 text-stone-400 hover:bg-red-50 hover:text-red-600" disabled={del.isPending} onClick={ask} aria-label="Sil" title="Sil">
          <svg viewBox="0 0 20 20" fill="currentColor" className="h-4 w-4"><path fillRule="evenodd" clipRule="evenodd" d="M8.75 1A2.75 2.75 0 0 0 6 3.75v.44c-.8.08-1.58.18-2.36.3a.75.75 0 1 0 .22 1.49l.15-.02.83 10.4A2.75 2.75 0 0 0 7.58 19h4.84a2.75 2.75 0 0 0 2.74-2.53l.84-10.4.15.02a.75.75 0 1 0 .22-1.49A41 41 0 0 0 14 4.19v-.44A2.75 2.75 0 0 0 11.25 1h-2.5ZM10 4c.84 0 1.67.03 2.5.08v-.33c0-.69-.56-1.25-1.25-1.25h-2.5c-.69 0-1.25.56-1.25 1.25v.33C8.33 4.03 9.16 4 10 4Z" /></svg>
        </button>
      )}
    </div>
  );
}

const COMP_CHIPS: Record<string, string> = {
  Proje: "bg-sky-50 text-sky-700 ring-sky-200", Odev: "bg-violet-50 text-violet-700 ring-violet-200",
  Uygulama: "bg-teal-50 text-teal-700 ring-teal-200", KisaSinav: "bg-amber-50 text-amber-800 ring-amber-200",
};

/** Bileşen satırı: ad, tür, yüzde (düzenlenebilir), durum ve işlemler. */
function ComponentRow({ course, exam, readOnly }: { course: Course; exam: ExamSummary; readOnly: boolean }) {
  const navigate = useNavigate();
  const qc = useQueryClient();
  const toast = useToast();
  const st = statusOf(exam);
  const reset = useReset(examName(exam));
  const [editing, setEditing] = useState(false);
  const [w, setW] = useState(String(exam.parentWeight ?? 0));
  const max = exam.parentType ? MAX_TOTAL - usedWeight(course, exam.parentType, exam.id) : 0;
  const save = useMutation({
    mutationFn: () => api.put(`/courses/${course.id}/exams/${exam.id}/parent-weight`, { parentWeight: Number(w.replace(",", ".")) }),
    onSuccess: async () => { setEditing(false); await qc.invalidateQueries({ queryKey: ["course"] }); toast.success(`${examName(exam)} yüzdesi güncellendi.`); },
    onError: (e) => toast.error(errorText(e)),
  });

  return (
    <div className="px-3 py-2.5">
      <div className="flex items-start gap-2">
        <span className={`mt-1.5 h-2 w-2 shrink-0 rounded-full ${st.dot}`} title={st.text} />
        <div className="min-w-0 flex-1">
          <div className="text-sm font-medium leading-snug text-stone-900">{examName(exam)}</div>
          <div className="mt-0.5 flex flex-wrap items-center gap-x-1.5 gap-y-0.5 text-xs text-stone-500">
            <span className={`rounded-full px-1.5 py-px text-[11px] font-medium ring-1 ${COMP_CHIPS[exam.type] ?? "bg-stone-50 text-stone-600 ring-stone-200"}`}>{examTypeLabel[exam.type]}</span>
            <span>{st.text}</span>
            {exam.isCompleted && <ReportStatusBadge status={exam.reportStatus} className="!px-1.5 !py-px !text-[11px]" />}
            {exam.average !== null && <span>· ort. {fmt(exam.average)}</span>}
          </div>
        </div>
        {exam.parentType && !editing && (
          <button disabled={readOnly} onClick={() => { setW(String(exam.parentWeight ?? 0)); setEditing(true); }}
            className="shrink-0 rounded-md px-1.5 py-0.5 text-sm font-semibold tabular-nums text-stone-800 enabled:hover:bg-orange-50 enabled:hover:text-orange-700"
            title={readOnly ? undefined : "Yüzdeyi değiştir"}>%{fmt(exam.parentWeight ?? 0, 0)}</button>
        )}
      </div>
      {editing && (
        <div className="mt-2 flex flex-wrap items-center gap-1.5 pl-4">
          <span className="text-xs text-stone-500">%</span>
          <input className="input h-8 w-16 px-2 py-1 text-sm" inputMode="decimal" autoFocus value={w} onChange={(e) => setW(e.target.value)}
            onKeyDown={(e) => { if (e.key === "Enter") save.mutate(); if (e.key === "Escape") setEditing(false); }} aria-label="Yüzde" />
          <button className="btn-primary btn-sm" disabled={save.isPending} onClick={() => save.mutate()}>Kaydet</button>
          <button className="text-xs text-stone-500 hover:text-stone-800" onClick={() => setEditing(false)}>Vazgeç</button>
          <span className="w-full text-[11px] text-stone-400">en çok %{fmt(max, 0)}</span>
        </div>
      )}
      {!readOnly && !editing && (
        <div className="mt-2 flex items-center gap-1.5 pl-4">
          <button className="btn-outline btn-sm" onClick={() => navigate(`/sinav/${exam.id}`)}>{exam.isCompleted ? "Düzenle" : "Devam et"}</button>
          {exam.isCompleted && <button className="btn-primary btn-sm" onClick={() => navigate(`/sinav/${exam.id}/rapor`)}>Analiz</button>}
          {!exam.isCompleted && (
            <button className="ml-auto rounded-md p-1.5 text-stone-400 hover:bg-red-50 hover:text-red-600" aria-label={`${examName(exam)} sil`} title="Sil"
              disabled={reset.pending} onClick={() => reset.ask(exam.id)}>
              <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4"><path d="M4 7h16M10 11v6M14 11v6M5 7l1 12a2 2 0 0 0 2 2h8a2 2 0 0 0 2-2l1-12M9 7V4h6v3" /></svg>
            </button>
          )}
        </div>
      )}
      {readOnly && exam.isCompleted && exam.reportStatus !== "Draft" && <Link className="mt-1 inline-block pl-4 text-sm font-medium text-orange-700 hover:underline" to={`/sinav/${exam.id}/rapor`}>Analiz</Link>}
    </div>
  );
}

function TermCard({ course }: { course: Course }) {
  const locked = !course.canEvaluateTerm;
  const canWrite = course.canWrite ?? true;
  const flow = useTermFlow(course.id).data;   // [RAPOR]
  const released = flow ? flow.status !== "Draft" : false;
  return (
    <div data-tour="donem-kart" className={`card flex flex-col p-5 ${locked ? "bg-stone-50" : "ring-2 ring-orange-300"}`}>
      <div className="flex items-center justify-between">
        <h2 className="text-xl">Dönem Değerlendirme</h2>
        <span className="text-xl" aria-hidden>{locked ? "🔒" : "📊"}</span>
      </div>
      <p className="mt-3 flex-1 text-sm text-stone-600">
        {locked
          ? "En az iki sınav girilmeden açılmaz: Vize ve Final (ya da Vize ve Bütünleme), bileşenleriyle birlikte tamamlanmalıdır."
          : canWrite
            ? "Tüm dönemi birlikte değerlendirir. Sınav raporları gönderildikten sonra dönem değerlendirmesi raporu en son gönderilir."
            : released ? "Dönem değerlendirmesi raporu gönderildi." : "Dönem değerlendirmesi raporu henüz gönderilmedi."}
      </p>
      {flow && <div className="mt-3"><TermFlowPanel courseId={course.id} flow={flow} compact /></div>}
      {locked ? <button className="btn-outline mt-4" disabled>Kilitli</button>
        : canWrite || released ? <Link to={`/ders/${course.id}/donem`} className="btn-gold mt-4">{canWrite ? "Dönem notlarını gör" : "Dönem raporunu aç"}</Link>
        : <button className="btn-outline mt-4" disabled>Gönderilmedi</button>}
    </div>
  );
}

// ------------------------------------------------------------------ yeni giriş / bileşen ekleme

const METHODS: { value: ExamMethod; title: string; text: string }[] = [
  { value: "MultipleChoice", title: "Çoktan seçmeli", text: "Optik okuyucu dosyası ve cevap anahtarıyla otomatik puanlama." },
  { value: "OpenEnded", title: "Açık uçlu", text: "Sorular tek tek, puanlar elle girilir." },
  { value: "Mixed", title: "Karma", text: "İlk sorular çoktan seçmeli (optikten), kalanlar açık uçlu (elle puan)." },
];

function MethodPicker({ value, onChange }: { value: ExamMethod; onChange: (m: ExamMethod) => void }) {
  return (
    <div className="grid gap-3 sm:grid-cols-3">
      {METHODS.map((o) => (
        <button key={o.value} type="button" onClick={() => onChange(o.value)}
          className={`rounded-xl border-2 p-4 text-left transition ${value === o.value ? "border-brand-goldDark bg-brand-goldSoft" : "border-stone-200 hover:border-stone-300"}`}>
          <div className="font-semibold text-brand-dark">{o.title}</div>
          <div className="mt-1 text-sm text-stone-600">{o.text}</div>
        </button>
      ))}
    </div>
  );
}

/** Vize / Final / Bütünleme için yeni giriş: yöntem seçimi. */
function StartExamModal({ courseId, type, onClose }: { courseId: number; type: ExamType; onClose: () => void }) {
  const navigate = useNavigate();
  const qc = useQueryClient();
  const [method, setMethod] = useState<ExamMethod>("MultipleChoice");
  const start = useMutation({
    mutationFn: () => api.post<Exam>(`/courses/${courseId}/exams`, { type, method }),
    onSuccess: (exam) => { qc.invalidateQueries({ queryKey: ["course", String(courseId)] }); onClose(); navigate(`/sinav/${exam.id}`); },
  });
  return (
    <Modal open wide title={`${examTypeLabel[type]} · Yeni sınav girişi`} onClose={onClose}
      footer={<>
        <button className="btn-outline" onClick={onClose}>Vazgeç</button>
        <button className="btn-primary" disabled={start.isPending} onClick={() => start.mutate()}>Başla →</button>
      </>}>
      <div className="space-y-4">
        <p className="text-sm text-stone-600">Sınav nasıl değerlendirilecek? Sonraki tüm adımlar bu seçime göre şekillenir.</p>
        <MethodPicker value={method} onChange={setMethod} />
        <ErrorText error={start.error} />
      </div>
    </Modal>
  );
}

/** Bir sınava bileşen (proje, ödev, uygulama, kısa sınav) ekler: tür, yüzde, ad ve yöntem. */
const PROJECT_MODES: { value: "Include" | "AddOnTop"; title: string; text: string }[] = [
  { value: "Include", title: "Sınava dahil", text: "Not, etkisi kadar sınav puanının yerine geçer." },
  { value: "AddOnTop", title: "Sınava ek olarak", text: "Not, etkisi kadar puana çevrilip sınav puanının üzerine eklenir." },
];

/** Bileşen ekleme: tür, ad (zorunlu), sınava dahil / ek, etki ve 3 sütunlu not dosyası (Öğrenci No, Ad Soyad, Not).
 *  Kayıt sınavın 4. adımındaki proje notlarıyla aynı yerde tutulur; puan hesabı oradan yapılır. */
function ComponentModal({ course, parent, onClose }: { course: Course; parent: ExamType; onClose: () => void }) {
  const navigate = useNavigate();
  const qc = useQueryClient();
  const toast = useToast();
  const exam = course.exams.find((e) => e.type === parent && !e.parentType);
  const ready = !!exam && exam.completedStep >= 1 && exam.studentCount > 0;
  const [kind, setKind] = useState<ExamType>("Proje");
  const [name, setName] = useState("");
  const [mode, setMode] = useState<"Include" | "AddOnTop">("Include");
  const [weight, setWeight] = useState("20");
  const [file, setFile] = useState<File | null>(null);
  const [reason, setReason] = useState("");
  const w = Number(weight.replace(",", "."));
  const includedNow = (exam?.projects ?? []).filter((p) => p.mode === "Include").reduce((n, p) => n + p.weight, 0);
  const weightOk = Number.isFinite(w) && w > 0 && w <= 100 && (mode !== "Include" || includedNow + w <= 100);
  const needReason = !!exam?.isCompleted;
  const nameOk = name.trim().length > 0;
  const label = examTypeLabel[kind];

  const add = useMutation({
    mutationFn: () => {
      const fd = new FormData();
      fd.append("file", file!);
      fd.append("name", name.trim());
      fd.append("kind", kind);
      fd.append("mode", mode);
      fd.append("weight", String(w));
      if (needReason) fd.append("reason", reason.trim());
      return api.post<{ matched: number; unmatched: string[] }>(`/exams/${exam!.id}/projects`, fd);
    },
    onSuccess: async (r) => {
      await qc.invalidateQueries({ queryKey: ["course", String(course.id)] });
      qc.invalidateQueries({ queryKey: ["grades", exam!.id] });
      toast.success(`${name.trim()}: ${r.matched} öğrencinin notu eklendi.`);
      if (r.unmatched.length > 0) toast.warning(`Sınıf listesinde bulunamayan ${r.unmatched.length} satır atlandı: ${r.unmatched.slice(0, 3).join(", ")}${r.unmatched.length > 3 ? "…" : ""}`, 6000);
      onClose();
    },
  });

  return (
    <Modal open wide title={`${examTypeLabel[parent]} sınavına bileşen ekle`} onClose={onClose}
      footer={<>
        <button className="btn-outline" onClick={onClose}>Vazgeç</button>
        <button className="btn-primary" disabled={!ready || !nameOk || !weightOk || !file || (needReason && !reason.trim()) || add.isPending}
          onClick={() => add.mutate()}>{add.isPending ? "Ekleniyor…" : "Bileşeni ekle"}</button>
      </>}>
      {!ready ? (
        <div className="space-y-4">
          <Alert kind="info">
            Bileşen notları öğrenci numarasıyla sınıf listesine eşlenir. Önce {examTypeLabel[parent]} girişinin 1. adımında sınıf listesini yükleyin.
          </Alert>
          {exam && <button className="btn-outline" onClick={() => { onClose(); navigate(`/sinav/${exam.id}`); }}>Girişe git</button>}
        </div>
      ) : (
        <div className="space-y-5">
          <div>
            <label className="label">Bileşen</label>
            <div className="inline-flex flex-wrap rounded-lg border border-stone-200 bg-stone-50 p-0.5">
              {COMPONENT_TYPES.map((t) => (
                <button key={t} type="button" onClick={() => setKind(t)}
                  className={`rounded-md px-4 py-1.5 text-sm font-medium ${kind === t ? "bg-brand-gold text-white shadow-sm" : "text-stone-600"}`}>{examTypeLabel[t]}</button>
              ))}
            </div>
          </div>
          <div className="grid gap-4 sm:grid-cols-[minmax(0,1fr)_auto]">
            <div>
              <label className="label">Ad</label>
              <input className="input" value={name} maxLength={80} placeholder={`Örn. ${label} 1`} onChange={(e) => setName(e.target.value)} />
              {!nameOk && name.length > 0 && <p className="mt-1 text-xs text-red-600">Ad boş olamaz.</p>}
            </div>
            <div>
              <label className="label">Etkisi</label>
              <div className="relative">
                <input className="input w-24 pr-11 text-center" inputMode="decimal" value={weight} onChange={(e) => setWeight(e.target.value)} />
                <span className="pointer-events-none absolute right-3 top-1/2 -translate-y-1/2 text-xs text-stone-400">puan</span>
              </div>
            </div>
          </div>
          <div className="grid gap-2 sm:grid-cols-2">
            {PROJECT_MODES.map((m) => (
              <button key={m.value} type="button" onClick={() => setMode(m.value)}
                className={`rounded-xl border-2 px-4 py-3 text-left transition ${mode === m.value ? "border-orange-500 bg-orange-50" : "border-stone-200 hover:border-stone-300"}`}>
                <div className="text-sm font-semibold text-stone-900">{m.title}</div>
                <div className="mt-0.5 text-xs text-stone-500">{m.text}</div>
              </button>
            ))}
          </div>
          {!weightOk && (
            <p className="text-xs text-red-600">
              {mode === "Include" && includedNow + w > 100
                ? `"Sınava dahil" bileşenlerin toplam etkisi 100'ü geçemez (şu an ${fmt(includedNow, 0)}).`
                : "Etki 0'dan büyük, en fazla 100 olmalıdır."}
            </p>
          )}
          <FileDrop key={kind} label={`${label} notları`} accept=".xlsx" file={file} onFile={setFile}
            hint={`Sütunlar: Öğrenci No · Ad Soyad · ${label} Notu (100 üzerinden)`} />
          {needReason && (
            <div>
              <label className="label">Değişiklik gerekçesi</label>
              <input className="input" value={reason} maxLength={300} placeholder="Sınav tamamlandığı için gerekçe zorunludur" onChange={(e) => setReason(e.target.value)} />
            </div>
          )}
          <ErrorText error={add.error} />
        </div>
      )}
    </Modal>
  );
}
