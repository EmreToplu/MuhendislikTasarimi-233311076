import { useMemo, useState } from "react";
import { Link, useNavigate, useParams } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../api/client";
import type { Course, Exam, ExamMethod, ExamSummary, ExamType } from "../api/types";
import { Alert, ErrorText, Modal, PageHeader, Spinner } from "../components/ui";
import { CourseFormModal } from "../components/CourseFormModal";
import { OutcomesModal } from "../components/OutcomesModal";
import { AssistantsModal } from "../components/AssistantsModal"; // [ROLLER]
import { errorText, useConfirm, useToast } from "../components/feedback";
import { clearDraft } from "./exam/draft";
import { COMPONENT_TYPES, examName, examTypeLabel, fmt, homePath, isDeanRole, methodLabel, semesterLabel } from "../lib/labels";
import { useAuth } from "../auth/AuthContext";

/**
 * Ders sayfası. Sınavlar boş başlar; "Yeni sınav oluştur" ile önce yöntem (çoktan seçmeli / açık uçlu / karma), sonra bileşen
 * (ara sınav, final, bütünleme, proje, ödev, uygulama, kısa sınav) seçilir. Proje, ödev, uygulama ve kısa sınav bir ana sınava
 * (vize / final / bütünleme) bağlanır ve o sınavın notunun belirlenen yüzdesini oluşturur; ana sınavın kartında listelenir.
 */
const MAIN_TYPES: ExamType[] = ["Vize", "Final", "Butunleme"];
const MAX_TOTAL = 99; // sunucuyla aynı: bileşenlerin toplamı en fazla %99

type Preset = { type?: ExamType; parent?: ExamType };

const componentsOf = (c: Course, parent: ExamType) =>
  c.exams.filter((e) => e.parentType === parent).sort((a, b) => COMPONENT_TYPES.indexOf(a.type) - COMPONENT_TYPES.indexOf(b.type) || (a.sequence ?? 0) - (b.sequence ?? 0));
const usedWeight = (c: Course, parent: ExamType, exceptId?: number) =>
  componentsOf(c, parent).filter((e) => e.id !== exceptId).reduce((n, e) => n + (e.parentWeight ?? 0), 0);

export default function CoursePage() {
  const { courseId } = useParams();
  const { user } = useAuth();
  const [preset, setPreset] = useState<Preset | null>(null);
  const [infoOpen, setInfoOpen] = useState(false);
  const [outcomesOpen, setOutcomesOpen] = useState(false);
  const [assistantsOpen, setAssistantsOpen] = useState(false); // [ROLLER]

  const course = useQuery({ queryKey: ["course", courseId], queryFn: () => api.get<Course>(`/courses/${courseId}`) });

  if (course.isLoading) return <Spinner />;
  if (course.error) return <ErrorText error={course.error} />;
  const c = course.data!;
  // [ROLLER] yazma: sorumlu/yardımcı; sorumlu: ders bilgisi; diğerleri (bölüm başkanı, dekanlık) salt-okuma
  const canWrite = c.canWrite ?? true;
  const isResponsible = c.isResponsible ?? true;
  const backTo = canWrite ? "/panel" : homePath(user?.role);

  const mains = MAIN_TYPES.filter((t) => c.exams.some((e) => e.type === t && !e.parentType) || componentsOf(c, t).length > 0);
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
                Yardımcılar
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
        <div className="mb-6"><Alert kind="info">Bu derse <b>yardımcı</b> olarak atandınız: sınav ve rapor işlemlerini yapabilirsiniz.</Alert></div>
      )}
      {!canWrite && (
        <div className="mb-6"><Alert kind="info">Bu ders <b>salt-okuma</b> olarak görüntüleniyor. Sınav girişi ve not işlemlerini yalnızca dersin sorumlu ya da yardımcı öğretim elemanı yapabilir.</Alert></div>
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
      {isResponsible && <AssistantsModal courseId={c.id} open={assistantsOpen} onClose={() => setAssistantsOpen(false)} />}

      <div className="grid items-start gap-4 md:grid-cols-2 xl:grid-cols-3">
        {mains.map((t) => (
          <MainExamCard key={t} course={c} type={t} readOnly={!canWrite}
            onCreateMain={() => setPreset({ type: t })} onAddComponent={() => setPreset({ parent: t })} />
        ))}
        {canWrite && (
          <button onClick={() => setPreset({})}
            className="group flex min-h-[13rem] flex-col items-center justify-center gap-3 rounded-2xl border-2 border-dashed border-stone-300 bg-white/60 p-6 text-center transition hover:border-orange-400 hover:bg-orange-50/50">
            <span className="flex h-12 w-12 items-center justify-center rounded-full bg-orange-100 text-orange-600 transition group-hover:bg-orange-500 group-hover:text-white">
              <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={2} strokeLinecap="round" className="h-6 w-6" aria-hidden><path d="M12 5v14M5 12h14" /></svg>
            </span>
            <span className="text-base font-semibold text-stone-900">Yeni sınav oluştur</span>
            <span className="max-w-[16rem] text-sm text-stone-500">Ara sınav, final, bütünleme ya da bunlara bağlı proje, ödev, uygulama, kısa sınav</span>
          </button>
        )}
        {mains.length === 0 && !canWrite && (
          <p className="rounded-2xl border border-dashed border-stone-300 p-6 text-center text-sm text-stone-500 md:col-span-2 xl:col-span-3">Bu derse henüz sınav eklenmedi.</p>
        )}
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

      <TermCard course={c} />

      {preset && <NewExamModal course={c} preset={preset} onClose={() => setPreset(null)} />}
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

/** Ana sınav kartı (Vize / Final / Bütünleme): sınavın kendisi ve ona bağlı bileşenler. */
function MainExamCard({ course, type, readOnly, onCreateMain, onAddComponent }: {
  course: Course; type: ExamType; readOnly: boolean; onCreateMain: () => void; onAddComponent: () => void;
}) {
  const navigate = useNavigate();
  const exam = course.exams.find((e) => e.type === type && !e.parentType);
  const comps = componentsOf(course, type);
  const compTotal = comps.reduce((n, e) => n + (e.parentWeight ?? 0), 0);
  const st = statusOf(exam);
  const reset = useReset(`${examTypeLabel[type]} girişi`);

  return (
    <div className="card flex flex-col p-5">
      <div className="flex items-start justify-between gap-2">
        <div>
          <h2 className="text-xl">{examTypeLabel[type]}</h2>
          <p className="mt-0.5 text-sm text-stone-500">
            {exam ? <>{methodLabel[exam.method]} · {exam.studentCount} öğrenci{exam.average !== null && <> · ort. <b className="text-stone-800">{fmt(exam.average)}</b></>}</>
              : "Sınavın kendisi henüz oluşturulmadı."}
          </p>
        </div>
        <span className={`badge shrink-0 ${st.cls}`}>{st.text}</span>
      </div>

      {comps.length > 0 && (
        <div className="mt-4">
          <WeightBar exam={type} comps={comps} />
          <div className="mt-3 divide-y divide-stone-100 rounded-xl border border-stone-200">
            {comps.map((e) => <ComponentRow key={e.id} course={course} exam={e} readOnly={readOnly} />)}
          </div>
        </div>
      )}

      <div className="mt-4 flex flex-1 flex-col justify-end gap-2">
        {exam && !readOnly && (
          <button className="btn-outline" onClick={() => navigate(`/sinav/${exam.id}`)}>{exam.isCompleted ? "Sınavı düzenle" : "Girişe devam et"}</button>
        )}
        {exam?.isCompleted && <button className="btn-primary" onClick={() => navigate(`/sinav/${exam.id}/rapor`)}>Analiz</button>}
        {!exam && !readOnly && <button className="btn-gold" onClick={onCreateMain}>+ {examTypeLabel[type]} sınavını oluştur</button>}
        {!readOnly && compTotal < MAX_TOTAL && (
          <button className="rounded-lg py-1.5 text-sm font-medium text-orange-700 hover:bg-orange-50" onClick={onAddComponent}>+ Bileşen ekle (proje, ödev, uygulama, kısa sınav)</button>
        )}
        {exam && !exam.isCompleted && !readOnly && (
          <button className="py-1 text-xs text-stone-400 hover:text-red-600" disabled={reset.pending} onClick={() => reset.ask(exam.id)}>Girişi sıfırla</button>
        )}
      </div>
    </div>
  );
}

const COMP_COLORS: Record<string, string> = { Proje: "bg-sky-400", Odev: "bg-violet-400", Uygulama: "bg-teal-400", KisaSinav: "bg-amber-400" };
const COMP_CHIPS: Record<string, string> = {
  Proje: "bg-sky-50 text-sky-700 ring-sky-200", Odev: "bg-violet-50 text-violet-700 ring-violet-200",
  Uygulama: "bg-teal-50 text-teal-700 ring-teal-200", KisaSinav: "bg-amber-50 text-amber-800 ring-amber-200",
};

/** Ana sınav notunun nasıl oluştuğu: sınavın kendisi + bileşenlerin yüzdeleri. */
function WeightBar({ exam, comps }: { exam: ExamType; comps: ExamSummary[] }) {
  const total = comps.reduce((n, e) => n + (e.parentWeight ?? 0), 0);
  return (
    <div>
      <div className="flex h-2.5 overflow-hidden rounded-full bg-stone-100">
        <div className="bg-orange-500" style={{ width: `${100 - total}%` }} title={`${examTypeLabel[exam]} sınavı %${fmt(100 - total, 0)}`} />
        {comps.map((e) => <div key={e.id} className={`${COMP_COLORS[e.type] ?? "bg-stone-400"} border-l border-white`} style={{ width: `${e.parentWeight ?? 0}%` }} title={`${examName(e)} %${fmt(e.parentWeight ?? 0, 0)}`} />)}
      </div>
      <p className="mt-1.5 text-xs text-stone-500">
        {examTypeLabel[exam]} notu: <span className="font-medium text-stone-700">sınav %{fmt(100 - total, 0)}</span>
        {comps.map((e) => <span key={e.id}> + {examName(e)} %{fmt(e.parentWeight ?? 0, 0)}</span>)}
      </p>
    </div>
  );
}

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
    <div className="flex flex-wrap items-center gap-x-3 gap-y-2 px-3 py-2.5">
      <span className={`h-2 w-2 shrink-0 rounded-full ${st.dot}`} title={st.text} />
      <div className="min-w-0 flex-1">
        <div className="flex flex-wrap items-center gap-x-2 gap-y-0.5">
          <span className="break-words text-sm font-medium text-stone-900">{examName(exam)}</span>
          <span className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-medium ring-1 ${COMP_CHIPS[exam.type] ?? "bg-stone-50 text-stone-600 ring-stone-200"}`}>{examTypeLabel[exam.type]}</span>
        </div>
        <div className="text-xs text-stone-500">{methodLabel[exam.method]} · {st.text}{exam.average !== null && ` · ort. ${fmt(exam.average)}`}</div>
      </div>
      {exam.parentType && (editing ? (
        <span className="flex items-center gap-1">
          <span className="text-xs text-stone-500">%</span>
          <input className="input h-8 w-16 px-2 py-1 text-sm" inputMode="decimal" autoFocus value={w} onChange={(e) => setW(e.target.value)}
            onKeyDown={(e) => { if (e.key === "Enter") save.mutate(); if (e.key === "Escape") setEditing(false); }} aria-label="Yüzde" />
          <button className="btn-primary btn-sm" disabled={save.isPending} onClick={() => save.mutate()}>Kaydet</button>
          <span className="text-[11px] text-stone-400">en çok %{fmt(max, 0)}</span>
        </span>
      ) : (
        <button disabled={readOnly} onClick={() => { setW(String(exam.parentWeight ?? 0)); setEditing(true); }}
          className="rounded-md px-2 py-0.5 text-sm font-semibold tabular-nums text-stone-800 enabled:hover:bg-orange-50 enabled:hover:text-orange-700"
          title={readOnly ? undefined : "Yüzdeyi değiştir"}>%{fmt(exam.parentWeight ?? 0, 0)}</button>
      ))}
      {!readOnly && (
        <span className="flex shrink-0 items-center gap-1">
          <button className="btn-outline btn-sm" onClick={() => navigate(`/sinav/${exam.id}`)}>{exam.isCompleted ? "Düzenle" : "Devam et"}</button>
          {exam.isCompleted && <button className="btn-primary btn-sm" onClick={() => navigate(`/sinav/${exam.id}/rapor`)}>Analiz</button>}
          {!exam.isCompleted && (
            <button className="rounded-md p-1.5 text-stone-400 hover:bg-red-50 hover:text-red-600" aria-label={`${examName(exam)} sil`} title="Sil"
              disabled={reset.pending} onClick={() => reset.ask(exam.id)}>
              <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4"><path d="M4 7h16M10 11v6M14 11v6M5 7l1 12a2 2 0 0 0 2 2h8a2 2 0 0 0 2-2l1-12M9 7V4h6v3" /></svg>
            </button>
          )}
        </span>
      )}
      {readOnly && exam.isCompleted && <Link className="text-sm font-medium text-orange-700 hover:underline" to={`/sinav/${exam.id}/rapor`}>Analiz</Link>}
    </div>
  );
}

function TermCard({ course }: { course: Course }) {
  const locked = !course.canEvaluateTerm;
  return (
    <div className={`card mt-6 flex flex-wrap items-center gap-4 p-5 ${locked ? "bg-stone-50" : "ring-2 ring-orange-300"}`}>
      <span className={`flex h-11 w-11 shrink-0 items-center justify-center rounded-xl ${locked ? "bg-stone-200 text-stone-500" : "bg-orange-100 text-orange-600"}`}>
        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-5 w-5" aria-hidden>
          {locked ? <path d="M7 11V7a5 5 0 0 1 10 0v4M5 11h14v10H5z" /> : <path d="M4 20V10m6 10V4m6 16v-7m4 7H2" />}
        </svg>
      </span>
      <div className="min-w-0 flex-1">
        <h2 className="text-lg">Dönem Değerlendirme</h2>
        <p className="text-sm text-stone-600">
          {locked
            ? "Vize ve Final (ya da Vize ve Bütünleme) bağlı bileşenleriyle birlikte tamamlanınca açılır."
            : "Dönem puanı ve harf notları hesaplanır; sınavlara bağlı bileşenler yüzdeleriyle sınav notuna katılır."}
        </p>
      </div>
      {locked ? <button className="btn-outline" disabled>Kilitli</button> : <Link to={`/ders/${course.id}/donem`} className="btn-gold">Dönem notlarını gör</Link>}
    </div>
  );
}

// ------------------------------------------------------------------ yeni sınav sihirbazı

const METHODS: { value: ExamMethod; title: string; text: string }[] = [
  { value: "MultipleChoice", title: "Çoktan seçmeli", text: "Optik okuyucu dosyası ve cevap anahtarıyla otomatik puanlama." },
  { value: "OpenEnded", title: "Açık uçlu", text: "Sorular tek tek, puanlar elle girilir." },
  { value: "Mixed", title: "Karma", text: "İlk sorular çoktan seçmeli (optikten), kalanlar açık uçlu (elle puan)." },
];
const FROM: Partial<Record<ExamType, string>> = { Proje: "projeden", Odev: "ödevden", Uygulama: "uygulamadan", KisaSinav: "kısa sınavdan" };
const KINDS: { value: ExamType; title: string; text: string }[] = [
  { value: "Vize", title: "Ara sınav (Vize)", text: "Dönem içi sınav" },
  { value: "Final", title: "Final", text: "Dönem sonu sınavı" },
  { value: "Butunleme", title: "Bütünleme", text: "Finalin yerine geçer" },
  { value: "Proje", title: "Proje", text: "Bir sınava bağlanır" },
  { value: "Odev", title: "Ödev", text: "Bir sınava bağlanır" },
  { value: "Uygulama", title: "Uygulama", text: "Bir sınava bağlanır" },
  { value: "KisaSinav", title: "Kısa sınav", text: "Bir sınava bağlanır" },
];

/**
 * Yeni sınav: 1) yöntem, 2) bileşen, 3) (proje/ödev/uygulama/kısa sınav ise) bağlı olduğu sınav ve yüzdesi.
 * preset.type: ana sınav kartından ("Vize sınavını oluştur") — bileşen adımı atlanır. preset.parent: kartın "+ Bileşen ekle"si.
 */
function NewExamModal({ course, preset, onClose }: { course: Course; preset: Preset; onClose: () => void }) {
  const navigate = useNavigate();
  const qc = useQueryClient();
  const [step, setStep] = useState(1);
  const [method, setMethod] = useState<ExamMethod>("MultipleChoice");
  const [kind, setKind] = useState<ExamType | null>(preset.type ?? null);
  const [parent, setParent] = useState<ExamType>(preset.parent ?? "Vize");
  const [weight, setWeight] = useState("20");
  const [title, setTitle] = useState("");

  const isComp = kind !== null && COMPONENT_TYPES.includes(kind);
  const existsMain = (t: ExamType) => course.exams.some((e) => e.type === t && !e.parentType);
  const lastStep = preset.type ? 1 : isComp ? 3 : 2;
  const free = useMemo(() => MAX_TOTAL - usedWeight(course, parent), [course, parent]);
  const w = Number(weight.replace(",", "."));
  const weightOk = Number.isFinite(w) && w >= 1 && w <= free;

  const start = useMutation({
    mutationFn: () => api.post<Exam>(`/courses/${course.id}/exams`, {
      type: kind, method,
      title: isComp ? title.trim() || null : null,
      parentType: isComp ? parent : null,
      parentWeight: isComp ? w : null,
    }),
    onSuccess: (exam) => {
      qc.invalidateQueries({ queryKey: ["course", String(course.id)] });
      onClose();
      navigate(`/sinav/${exam.id}`);
    },
  });

  const canNext = step === 1 || (step === 2 && kind !== null) || (step === 3 && weightOk);
  const heading = preset.type ? `${examTypeLabel[preset.type]} sınavı` : preset.parent ? `${examTypeLabel[preset.parent]} sınavına bileşen ekle` : "Yeni sınav oluştur";
  const steps = preset.type ? ["Yöntem"] : isComp || preset.parent ? ["Yöntem", "Bileşen", "Bağlı sınav"] : ["Yöntem", "Bileşen"];

  return (
    <Modal open wide title={heading} onClose={onClose}
      footer={
        <>
          {step > 1 ? <button className="btn-outline" onClick={() => setStep(step - 1)}>← Geri</button> : <button className="btn-outline" onClick={onClose}>Vazgeç</button>}
          {step < lastStep
            ? <button className="btn-primary" disabled={!canNext} onClick={() => setStep(step + 1)}>İleri →</button>
            : <button className="btn-primary" disabled={!canNext || kind === null || start.isPending} onClick={() => start.mutate()}>{start.isPending ? "Oluşturuluyor…" : "Oluştur ve başla →"}</button>}
        </>
      }>
      <div className="space-y-5">
        {steps.length > 1 && (
          <ol className="flex items-center gap-2 text-xs">
            {steps.map((s, i) => (
              <li key={s} className="flex items-center gap-2">
                <span className={`flex h-5 w-5 items-center justify-center rounded-full font-semibold ${i + 1 <= step ? "bg-orange-500 text-white" : "bg-stone-200 text-stone-500"}`}>{i + 1}</span>
                <span className={i + 1 === step ? "font-medium text-stone-900" : "text-stone-500"}>{s}</span>
                {i < steps.length - 1 && <span className="mx-1 h-px w-6 bg-stone-300" />}
              </li>
            ))}
          </ol>
        )}

        {step === 1 && (
          <>
            <p className="text-sm text-stone-600">Sınav nasıl değerlendirilecek? Sonraki adımlar bu seçime göre şekillenir.</p>
            <div className="grid gap-3 sm:grid-cols-3">
              {METHODS.map((o) => (
                <button key={o.value} type="button" onClick={() => setMethod(o.value)}
                  className={`rounded-xl border-2 p-4 text-left transition ${method === o.value ? "border-brand-goldDark bg-brand-goldSoft" : "border-stone-200 hover:border-stone-300"}`}>
                  <div className="font-semibold text-brand-dark">{o.title}</div>
                  <div className="mt-1 text-sm text-stone-600">{o.text}</div>
                </button>
              ))}
            </div>
          </>
        )}

        {step === 2 && (
          <>
            <p className="text-sm text-stone-600">Bu sınav hangi bileşen? Proje, ödev, uygulama ve kısa sınav bir ana sınava bağlanır.</p>
            <div className="grid gap-3 sm:grid-cols-4">
              {KINDS.filter((k) => !preset.parent || COMPONENT_TYPES.includes(k.value)).map((k) => {
                const taken = !COMPONENT_TYPES.includes(k.value) && existsMain(k.value);
                return (
                  <button key={k.value} type="button" disabled={taken} onClick={() => setKind(k.value)}
                    className={`rounded-xl border-2 p-3 text-left transition disabled:cursor-not-allowed disabled:opacity-50 ${
                      kind === k.value ? "border-brand-goldDark bg-brand-goldSoft" : "border-stone-200 enabled:hover:border-stone-300"}`}>
                    <div className="font-semibold text-brand-dark">{k.title}</div>
                    <div className="mt-0.5 text-xs text-stone-500">{taken ? "Bu derste zaten var" : k.text}</div>
                  </button>
                );
              })}
            </div>
          </>
        )}

        {step === 3 && kind && (
          <>
            <div>
              <label className="label">{examTypeLabel[kind]} hangi sınava ait?</label>
              <div className="inline-flex rounded-lg border border-stone-200 bg-stone-50 p-0.5">
                {MAIN_TYPES.map((t) => (
                  <button key={t} type="button" disabled={!!preset.parent && preset.parent !== t} onClick={() => setParent(t)}
                    className={`rounded-md px-4 py-1.5 text-sm font-medium disabled:opacity-40 ${parent === t ? "bg-brand-gold text-white shadow-sm" : "text-stone-600"}`}>
                    {examTypeLabel[t]}
                  </button>
                ))}
              </div>
            </div>
            <div className="grid gap-4 sm:grid-cols-2">
              <div>
                <label className="label">{examTypeLabel[parent]} notunun yüzde kaçı bu {FROM[kind] ?? "bileşenden"} gelecek?</label>
                <div className="flex items-center gap-2">
                  <span className="text-stone-500">%</span>
                  <input className="input w-28" inputMode="decimal" value={weight} onChange={(e) => setWeight(e.target.value)} />
                </div>
                <p className={`mt-1 text-xs ${weightOk ? "text-stone-500" : "text-red-600"}`}>
                  {free < 1 ? `${examTypeLabel[parent]} sınavına başka bileşen eklenemez; bileşenler zaten %${MAX_TOTAL} kullanıyor.`
                    : weightOk ? `${examTypeLabel[parent]} notu: sınavın kendisi %${fmt(100 - usedWeight(course, parent) - w, 0)}, bileşenler %${fmt(usedWeight(course, parent) + w, 0)}.`
                      : `1 ile ${fmt(free, 0)} arasında bir değer girin.`}
                </p>
              </div>
              <div>
                <label className="label">Ad (isteğe bağlı)</label>
                <input className="input" value={title} maxLength={80} placeholder={`Örn. ${examTypeLabel[kind]} ${componentsOf(course, parent).filter((e) => e.type === kind).length + 1}`} onChange={(e) => setTitle(e.target.value)} />
              </div>
            </div>
            {componentsOf(course, parent).length > 0 && (
              <p className="text-xs text-stone-500">
                {examTypeLabel[parent]} sınavına bağlı olanlar: {componentsOf(course, parent).map((e) => `${examName(e)} %${fmt(e.parentWeight ?? 0, 0)}`).join(", ")}
              </p>
            )}
          </>
        )}
        <ErrorText error={start.error} />
      </div>
    </Modal>
  );
}
