import { useState } from "react";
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
import { EvaluationPlanModal } from "../components/EvaluationPlanModal";

const EXAM_TYPES: ExamType[] = ["Vize", "Final", "Butunleme"];

/** Ders Yönetimi: Vize, Final, Bütünleme ve Dönem Değerlendirme. */
export default function CoursePage() {
  const { courseId } = useParams();
  const { user } = useAuth();
  const [startType, setStartType] = useState<ExamType | null>(null);
  const [startComponent, setStartComponent] = useState(false); // [SINAV] "+ Bileşen ekle"
  const [planOpen, setPlanOpen] = useState(false);
  const [infoOpen, setInfoOpen] = useState(false);
  const [outcomesOpen, setOutcomesOpen] = useState(false);
  const [assistantsOpen, setAssistantsOpen] = useState(false); // [ROLLER]

  const course = useQuery({ queryKey: ["course", courseId], queryFn: () => api.get<Course>(`/courses/${courseId}`) });

  if (course.isLoading) return <Spinner />;
  if (course.error) return <ErrorText error={course.error} />;
  const c = course.data!;
  // [ROLLER] yazma: sorumlu/yardımcı; sorumlu: ders bilgisi ve yardımcı yönetimi; diğerleri (bölüm başkanı, dekanlık) salt-okuma
  const canWrite = c.canWrite ?? true;
  const isResponsible = c.isResponsible ?? true;
  // [ROLLER] Yazma yetkisi olmayan (bölüm başkanı / dekanlık) dersi yönetim sayfasından açar; geri dönüş oraya
  const backTo = canWrite ? "/panel" : homePath(user?.role);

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
            {isResponsible && <button className="btn-outline" onClick={() => setPlanOpen(true)}>
              <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4 text-orange-600" aria-hidden>
                <path d="M4 20V10m6 10V4m6 16v-7m4 7H2" />
              </svg>
              Değerlendirme planı
            </button>}
            {/* [RAPOR] */}
            {canWrite && <Link to={`/ders/${c.id}/soru-bankasi`} className="btn-outline">Soru bankası</Link>}
            {canWrite && <Link to={`/ders/${c.id}/iyilestirme`} className="btn-outline">Sürekli iyileştirme</Link>}
          </>
        }
      />
      {c.myRole === "Assistant" && (
        <div className="mb-6"><Alert kind="info">Bu derse <b>yardımcı öğretim elemanı</b> olarak atandınız: sınav, puanlama, eşleştirme ve rapor işlemlerini yapabilirsiniz; ders bilgilerini değiştiremez ve yardımcı atayamazsınız.</Alert></div>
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
      {isResponsible && <EvaluationPlanModal courseId={c.id} open={planOpen} onClose={() => setPlanOpen(false)} />}

      <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-4">
        {EXAM_TYPES.map((t) => (
          <ExamCard key={t} type={t} exam={c.exams.find((e) => e.type === t)} onStart={() => setStartType(t)} readOnly={!canWrite} />
        ))}
        <TermCard course={c} />
      </div>

      {/* [SINAV] Proje / Ödev / Uygulama / Kısa sınav bileşenleri: birden fazla olabilir */}
      <section className="mt-8">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div>
            <h2>Diğer bileşenler</h2>
            <p className="text-sm text-stone-500">Proje, ödev, uygulama ve kısa sınavlar; her türden birden fazla eklenebilir. Ağırlıkları “Değerlendirme planı”ndan belirleyin.</p>
          </div>
          {canWrite && <button className="btn-gold" onClick={() => { setStartComponent(true); setStartType("KisaSinav"); }}>+ Bileşen ekle</button>}
        </div>
        {c.exams.filter((e) => COMPONENT_TYPES.includes(e.type)).length === 0 ? (
          <p className="mt-3 rounded-xl border border-dashed border-stone-300 px-4 py-6 text-center text-sm text-stone-500">Henüz bileşen eklenmedi.</p>
        ) : (
          <div className="mt-4 grid gap-4 md:grid-cols-2 xl:grid-cols-4">
            {c.exams.filter((e) => COMPONENT_TYPES.includes(e.type)).map((e) => (
              <ExamCard key={e.id} type={e.type} exam={e} label={examName(e)} onStart={() => undefined} readOnly={!canWrite} />
            ))}
          </div>
        )}
      </section>

      <StartExamModal
        courseId={c.id}
        type={startType}
        component={startComponent}
        onClose={() => { setStartType(null); setStartComponent(false); }}
      />
    </div>
  );
}

function ExamCard({ type, exam, onStart, readOnly = false, label }: { type: ExamType; exam?: ExamSummary; onStart: () => void; readOnly?: boolean; label?: string }) {
  const navigate = useNavigate();
  const qc = useQueryClient();
  const confirm = useConfirm();
  const toast = useToast();
  // Yarım kalan girişi sıfırla (yöntem yanlış seçildiyse vb.); tamamlanmış sınavda gösterilmez
  const reset = useMutation({
    mutationFn: (id: number) => api.del(`/exams/${id}`),
    onSuccess: async (_r, id) => {
      ["answer-key", "matching", "grades"].forEach((k) => clearDraft(`${id}:${k}`));
      qc.removeQueries({ queryKey: ["exam", String(id)] });
      await qc.invalidateQueries({ queryKey: ["course"] });
      toast.success(`${label ?? examTypeLabel[type]} girişi sıfırlandı. Yeni giriş başlatabilirsiniz.`);
    },
    onError: (e) => toast.error(errorText(e)),
  });
  const askReset = async () => {
    if (!exam) return;
    const ok = await confirm({
      title: `${label ?? examTypeLabel[type]} girişi sıfırlansın mı?`,
      message: "Bu girişte yüklenen dosyalar ve yapılan tüm işlemler silinir. Ardından yöntemi (çoktan seçmeli / açık uçlu) yeniden seçerek baştan başlayabilirsiniz.",
      confirmText: "Sıfırla",
      tone: "danger",
    });
    if (ok) reset.mutate(exam.id);
  };
  const status = !exam
    ? { text: "Henüz girilmedi", cls: "bg-stone-100 text-stone-600" }
    : exam.isCompleted
      ? { text: "Tamamlandı", cls: "bg-emerald-100 text-emerald-800" }
      : { text: `Devam ediyor · Adım ${Math.min(exam.completedStep + 1, 5)}/5`, cls: "bg-amber-100 text-amber-800" };

  return (
    <div className="card flex flex-col p-5">
      <div className="flex items-center justify-between">
        <h2 className="text-xl">{label ?? examTypeLabel[type]}</h2>
        <span className={`badge ${status.cls}`}>{status.text}</span>
      </div>
      <div className="mt-3 flex-1 space-y-1 text-sm text-stone-600">
        {exam ? (
          <>
            <p>{methodLabel[exam.method]} · {exam.studentCount} öğrenci</p>
            {exam.average !== null && <p>Sınıf ortalaması: <b className="text-brand-dark">{fmt(exam.average)}</b></p>}
          </>
        ) : (
          <p>{readOnly ? "Bu sınav için henüz giriş yapılmadı." : "Sınav sonuçlarını girmek için yeni giriş başlatın."}</p>
        )}
      </div>
      <div className="mt-4 flex flex-col gap-2">
        {/* Giriş yapıldıktan sonra yeni giriş açılamaz; yalnızca düzenlenir */}
        {!exam && !readOnly && <button className="btn-gold" onClick={onStart}>+ Yeni sınav girişi</button>}
        {exam && !readOnly && (
          <button className="btn-outline" onClick={() => navigate(`/sinav/${exam.id}`)}>
            {exam.isCompleted ? "Sınavı düzenle" : "Girişe devam et"}
          </button>
        )}
        {exam?.isCompleted && (
          <button className="btn-primary" onClick={() => navigate(`/sinav/${exam.id}/rapor`)}>Analiz</button>
        )}
        {exam && !exam.isCompleted && !readOnly && (
          <button className="btn-danger" disabled={reset.isPending} onClick={askReset}>
            {reset.isPending ? "Sıfırlanıyor…" : "Girişi sıfırla"}
          </button>
        )}
      </div>
    </div>
  );
}

function TermCard({ course }: { course: Course }) {
  const locked = !course.canEvaluateTerm;
  return (
    <div className={`card flex flex-col p-5 ${locked ? "bg-stone-50" : "ring-2 ring-orange-300"}`}>
      <div className="flex items-center justify-between">
        <h2 className="text-xl">Dönem Değerlendirme</h2>
        <span className="text-xl" aria-hidden>{locked ? "🔒" : "📊"}</span>
      </div>
      <p className="mt-3 flex-1 text-sm text-stone-600">
        {locked
          ? "En az iki sınav girilmeden açılmaz: Vize ve Final (ya da Vize ve Bütünleme) tamamlanmalıdır."
          : "Tüm dönemi birlikte değerlendirir; dönem puanı ve harf notları hesaplanır."}
      </p>
      {locked ? (
        <button className="btn-outline mt-4" disabled>Kilitli</button>
      ) : (
        <Link to={`/ders/${course.id}/donem`} className="btn-gold mt-4">Dönem notlarını gör</Link>
      )}
    </div>
  );
}

/** Yeni sınav girişi: önce yöntem (çoktan seçmeli / açık uçlu / karma) seçimi. component=true: "+ Bileşen ekle" (tür ve ad da seçilir). */
function StartExamModal({ courseId, type, component, onClose }: {
  courseId: number;
  type: ExamType | null;
  component: boolean;
  onClose: () => void;
}) {
  const navigate = useNavigate();
  const qc = useQueryClient();
  const [method, setMethod] = useState<ExamMethod>("MultipleChoice");
  const [compType, setCompType] = useState<ExamType>("KisaSinav");
  const [title, setTitle] = useState("");
  const effType = component ? compType : type;

  const start = useMutation({
    mutationFn: () => api.post<Exam>(`/courses/${courseId}/exams`, { type: effType, method, title: component ? title.trim() || null : null }),
    onSuccess: (exam) => {
      qc.invalidateQueries({ queryKey: ["course", String(courseId)] });
      setTitle("");
      onClose();
      navigate(`/sinav/${exam.id}`);
    },
  });

  const options: { value: ExamMethod; title: string; text: string }[] = [
    { value: "MultipleChoice", title: "Çoktan seçmeli", text: "Optik okuyucu dosyası ve cevap anahtarıyla otomatik puanlama." },
    { value: "OpenEnded", title: "Açık uçlu", text: "Sorular tek tek, puanlar elle girilir." },
    { value: "Mixed", title: "Karma", text: "İlk sorular çoktan seçmeli (optikten), kalanlar açık uçlu (elle puan)." },
  ];

  return (
    <Modal open={type !== null} wide title={component ? "Bileşen ekle" : `${type ? examTypeLabel[type] : ""} · Yeni sınav girişi`} onClose={onClose}
      footer={
        <>
          <button className="btn-outline" onClick={onClose}>Vazgeç</button>
          <button className="btn-primary" disabled={start.isPending} onClick={() => start.mutate()}>Başla →</button>
        </>
      }>
      <div className="space-y-4">
        {component && (
          <div className="grid gap-3 sm:grid-cols-2">
            <div>
              <label className="label">Bileşen türü</label>
              <select className="input" value={compType} onChange={(e) => setCompType(e.target.value as ExamType)}>
                {COMPONENT_TYPES.map((t) => <option key={t} value={t}>{examTypeLabel[t]}</option>)}
              </select>
            </div>
            <div>
              <label className="label">Ad (isteğe bağlı)</label>
              <input className="input" value={title} maxLength={80} placeholder={`Örn. ${examTypeLabel[compType]} 1`} onChange={(e) => setTitle(e.target.value)} />
            </div>
          </div>
        )}
        <p className="text-sm text-stone-600">Sınav nasıl değerlendirilecek? Sonraki tüm adımlar bu seçime göre şekillenir.</p>
        <div className="grid gap-3 sm:grid-cols-3">
          {options.map((o) => (
            <button key={o.value} type="button" onClick={() => setMethod(o.value)}
              className={`rounded-xl border-2 p-4 text-left transition ${
                method === o.value ? "border-brand-goldDark bg-brand-goldSoft" : "border-stone-200 hover:border-stone-300"
              }`}>
              <div className="font-semibold text-brand-dark">{o.title}</div>
              <div className="mt-1 text-sm text-stone-600">{o.text}</div>
            </button>
          ))}
        </div>
        <ErrorText error={start.error} />
      </div>
    </Modal>
  );
}
