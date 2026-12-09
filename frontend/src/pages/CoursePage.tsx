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
  // [ROLLER] yazma: sorumlu/yardımcı; sorumlu: ders bilgisi; diğerleri (bölüm başkanı, dekanlık) salt-okuma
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

      <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-4">
        {MAIN_TYPES.map((t) => (
          <MainExamCard key={t} course={c} type={t} readOnly={!canWrite}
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
function MainExamCard({ course, type, readOnly, onCreateMain, onAddComponent }: {
  course: Course; type: ExamType; readOnly: boolean; onCreateMain: () => void; onAddComponent: () => void;
}) {
  const navigate = useNavigate();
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
    <div className="card flex flex-col p-5">
      <div className="flex items-center justify-between gap-2">
        <h2 className="text-xl">{examTypeLabel[type]}</h2>
        <span className={`badge ${status.cls}`}>{status.text}</span>
      </div>
      <div className="mt-3 space-y-1 text-sm text-stone-600">
        {exam ? (
          <>
            <p>{methodLabel[exam.method]} · {exam.studentCount} öğrenci</p>
            {exam.average !== null && <p>Sınıf ortalaması: <b className="text-brand-dark">{fmt(exam.average)}</b></p>}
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
              <div key={`p${i}`} className="flex items-center gap-2 px-3 py-2" title="Sınavın 4. adımında (Not Düzenleme) eklendi">
                <span className="h-2 w-2 shrink-0 rounded-full bg-sky-400" />
                <div className="min-w-0 flex-1">
                  <div className="flex flex-wrap items-center gap-x-2 gap-y-0.5">
                    <span className="break-words text-sm font-medium text-stone-900">{p.name || "Proje notu"}</span>
                    <span className="rounded-full bg-sky-50 px-2 py-0.5 text-[11px] font-medium text-sky-700 ring-1 ring-sky-200">Proje notu</span>
                  </div>
                  <div className="text-xs text-stone-500">{p.mode === "Include" ? "Sınav notuna dahil" : "Sınav notunun üzerine eklenir"} · 4. adımda</div>
                </div>
                <span className="text-sm font-semibold tabular-nums text-stone-800">%{fmt(p.weight, 0)}</span>
              </div>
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
        {exam?.isCompleted && <button className="btn-primary" onClick={() => navigate(`/sinav/${exam.id}/rapor`)}>Analiz</button>}
        {exam && !exam.isCompleted && !readOnly && (
          <button className="btn-danger" disabled={reset.pending} onClick={() => reset.ask(exam.id)}>{reset.pending ? "Sıfırlanıyor…" : "Girişi sıfırla"}</button>
        )}
        {!readOnly && compTotal < MAX_TOTAL && (
          <button className="rounded-lg py-1.5 text-sm font-medium text-orange-700 hover:bg-orange-50" onClick={onAddComponent}>+ Bileşen ekle</button>
        )}
      </div>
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
      {readOnly && exam.isCompleted && <Link className="mt-1 inline-block pl-4 text-sm font-medium text-orange-700 hover:underline" to={`/sinav/${exam.id}/rapor`}>Analiz</Link>}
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
          ? "En az iki sınav girilmeden açılmaz: Vize ve Final (ya da Vize ve Bütünleme), bileşenleriyle birlikte tamamlanmalıdır."
          : "Tüm dönemi birlikte değerlendirir; dönem puanı ve harf notları hesaplanır."}
      </p>
      {locked ? <button className="btn-outline mt-4" disabled>Kilitli</button> : <Link to={`/ders/${course.id}/donem`} className="btn-gold mt-4">Dönem notlarını gör</Link>}
    </div>
  );
}

// ------------------------------------------------------------------ yeni giriş / bileşen ekleme

const METHODS: { value: ExamMethod; title: string; text: string }[] = [
  { value: "MultipleChoice", title: "Çoktan seçmeli", text: "Optik okuyucu dosyası ve cevap anahtarıyla otomatik puanlama." },
  { value: "OpenEnded", title: "Açık uçlu", text: "Sorular tek tek, puanlar elle girilir." },
  { value: "Mixed", title: "Karma", text: "İlk sorular çoktan seçmeli (optikten), kalanlar açık uçlu (elle puan)." },
];
const FROM: Partial<Record<ExamType, string>> = { Proje: "projeden", Odev: "ödevden", Uygulama: "uygulamadan", KisaSinav: "kısa sınavdan" };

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
function ComponentModal({ course, parent, onClose }: { course: Course; parent: ExamType; onClose: () => void }) {
  const navigate = useNavigate();
  const qc = useQueryClient();
  const [kind, setKind] = useState<ExamType>("Proje");
  const [method, setMethod] = useState<ExamMethod>("OpenEnded");
  const [weight, setWeight] = useState("20");
  const [title, setTitle] = useState("");
  const free = useMemo(() => MAX_TOTAL - usedWeight(course, parent), [course, parent]);
  const w = Number(weight.replace(",", "."));
  const weightOk = Number.isFinite(w) && w >= 1 && w <= free;
  const start = useMutation({
    mutationFn: () => api.post<Exam>(`/courses/${course.id}/exams`, { type: kind, method, title: title.trim() || null, parentType: parent, parentWeight: w }),
    onSuccess: (exam) => { qc.invalidateQueries({ queryKey: ["course", String(course.id)] }); onClose(); navigate(`/sinav/${exam.id}`); },
  });
  const used = usedWeight(course, parent);
  return (
    <Modal open wide title={`${examTypeLabel[parent]} sınavına bileşen ekle`} onClose={onClose}
      footer={<>
        <button className="btn-outline" onClick={onClose}>Vazgeç</button>
        <button className="btn-primary" disabled={!weightOk || start.isPending} onClick={() => start.mutate()}>{start.isPending ? "Ekleniyor…" : "Ekle ve başla →"}</button>
      </>}>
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
        <div className="grid gap-4 sm:grid-cols-2">
          <div>
            <label className="label">{examTypeLabel[parent]} notunun yüzde kaçı bu {FROM[kind] ?? "bileşenden"} gelecek?</label>
            <div className="flex items-center gap-2">
              <span className="text-stone-500">%</span>
              <input className="input w-28" inputMode="decimal" value={weight} onChange={(e) => setWeight(e.target.value)} />
            </div>
            <p className={`mt-1 text-xs ${weightOk ? "text-stone-500" : "text-red-600"}`}>
              {free < 1 ? `${examTypeLabel[parent]} sınavına başka bileşen eklenemez.`
                : weightOk ? `${examTypeLabel[parent]} notu: sınav %${fmt(100 - used - w, 0)}, bileşenler %${fmt(used + w, 0)}.`
                  : `1 ile ${fmt(free, 0)} arasında bir değer girin.`}
            </p>
          </div>
          <div>
            <label className="label">Ad (isteğe bağlı)</label>
            <input className="input" value={title} maxLength={80} placeholder={`Örn. ${examTypeLabel[kind]} ${componentsOf(course, parent).filter((e) => e.type === kind).length + 1}`} onChange={(e) => setTitle(e.target.value)} />
          </div>
        </div>
        <div>
          <label className="label">Nasıl değerlendirilecek?</label>
          <MethodPicker value={method} onChange={setMethod} />
        </div>
        <ErrorText error={start.error} />
      </div>
    </Modal>
  );
}
