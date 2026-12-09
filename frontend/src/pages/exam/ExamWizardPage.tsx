import { useEffect, useState, type ReactNode } from "react";
import { usePageTour } from "../../components/Tour";
import { Link, useParams } from "react-router-dom";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { Exam } from "../../api/types";
import { ErrorText, Spinner } from "../../components/ui";
import { examHeading, methodLabel } from "../../lib/labels";
import Step1Upload from "./Step1Upload";
import Step2AnswerKey from "./Step2AnswerKey";
import Step3Matching from "./Step3Matching";
import Step4Grades from "./Step4Grades";
import Step5Outcomes from "./Step5Outcomes";

export interface StepProps {
  exam: Exam;
  /** Adım kaydedildi → sınavı tazele ve sonraki adıma geç. */
  onDone: () => Promise<void> | void;
  onBack: () => void;
}

const STEPS = [
  { title: "Dosya Yükleme", hint: "Optik dosyası ve sınıf listesi" },
  { title: "Cevap Anahtarı", hint: "Kitapçığa göre doğru şıklar" },
  { title: "Veri Eşleştirme", hint: "Öğrenci ↔ optik kaydı" },
  { title: "Not Düzenleme", hint: "Puan, bonus, proje notu" },
  { title: "Öğrenme Çıktıları", hint: "Hangi soru neyi ölçüyor" },
];

// [SINAV] Karma: ilk K soru çoktan seçmeli (optik), kalanı açık uçlu
const MIXED_STEPS = [
  { title: "Dosya Yükleme", hint: "Optik dosyası ve sınıf listesi" },
  { title: "Cevap Anahtarı", hint: "Çoktan seçmeli + açık uçlu puanlar" },
  { title: "Veri Eşleştirme", hint: "Öğrenci ↔ optik kaydı" },
  { title: "Not Düzenleme", hint: "Açık uçlu puanlar, bonus, proje" },
  { title: "Öğrenme Çıktıları", hint: "Hangi soru neyi ölçüyor" },
];

const OPEN_STEPS = [
  { title: "Dosya Yükleme", hint: "Sınıf listesi" },
  { title: "Sorular", hint: "Soru sayısı ve puanları" },
  { title: "Öğrenci Listesi", hint: "Eşleştirme gerekmez" },
  { title: "Puan Girişi", hint: "Soru soru puanlar, bonus, proje" },
  { title: "Öğrenme Çıktıları", hint: "Hangi soru neyi ölçüyor" },
];

export default function ExamWizardPage() {
  const { examId } = useParams();
  const qc = useQueryClient();
  const exam = useQuery({ queryKey: ["exam", examId], queryFn: () => api.get<Exam>(`/exams/${examId}`) });
  const [step, setStep] = useState<number | null>(null);
  usePageTour(step ? `sinav.${step}` : null);

  // İlk açılışta kalınan adımdan devam et
  useEffect(() => {
    if (exam.data && step === null) setStep(Math.min(exam.data.completedStep + 1, 5));
  }, [exam.data, step]);

  if (exam.isLoading || step === null) return <Spinner />;
  if (exam.error) return <ErrorText error={exam.error} />;
  const e = exam.data!;
  const steps = e.method === "MultipleChoice" ? STEPS : e.method === "Mixed" ? MIXED_STEPS : OPEN_STEPS;
  const frontier = Math.min(e.completedStep + 1, 5); // açılmış en ileri adım

  const goNext = async () => {
    await qc.invalidateQueries({ queryKey: ["exam", examId] });
    qc.invalidateQueries({ queryKey: ["course", String(e.courseId)] });
    setStep((s) => Math.min((s ?? 1) + 1, 5));
    window.scrollTo({ top: 0, behavior: "smooth" });
  };
  const goBack = () => setStep((s) => Math.max((s ?? 1) - 1, 1));

  const props: StepProps = { exam: e, onDone: goNext, onBack: goBack };

  return (
    <div>
      <Link to={`/ders/${e.courseId}`} className="inline-flex items-center gap-1 text-sm text-stone-500 hover:text-stone-900">
        <span aria-hidden>←</span> {e.courseCode} · {e.courseName}
      </Link>
      <div className="mb-6 mt-2 flex flex-wrap items-center gap-3">
        <h1>{examHeading(e)} Girişi</h1>
        <span className="badge bg-stone-100 text-stone-600">{methodLabel[e.method]}</span>
        {e.completedStep >= 5 && (
          <Link to={`/sinav/${e.id}/rapor`} className="btn-outline btn-sm ml-auto">Raporu gör →</Link>
        )}
      </div>

      {/* Adım göstergesi
          yeşil  = tamamlanmış adım (bakılıyorsa koyu yeşil)
          turuncu = açılmış en ileri adım
          gri    = henüz açılmamış */}
      <ol data-tour="sinav-adimlar" className="mb-8 grid grid-cols-5 gap-2 rounded-2xl border border-stone-200/80 bg-white p-2">
        {steps.map((s, i) => {
          const n = i + 1;
          const done = e.completedStep >= n;
          const isFrontier = n === frontier && !done;
          const reachable = n <= frontier;
          const active = n === step;

          const circle = done
            ? active ? "bg-emerald-700 text-white ring-4 ring-emerald-100" : "bg-emerald-500 text-white"
            : isFrontier
              ? active ? "bg-orange-500 text-white ring-4 ring-orange-100" : "bg-orange-500 text-white"
              : "bg-stone-100 text-stone-400";
          const title = !reachable ? "text-stone-400" : active ? "text-stone-900" : "text-stone-600";
          const box = active ? (done ? "bg-emerald-50/70" : "bg-orange-50/70") : reachable ? "hover:bg-stone-50" : "";

          return (
            <li key={n}>
              <button
                type="button"
                disabled={!reachable}
                onClick={() => setStep(n)}
                aria-current={active ? "step" : undefined}
                className={`flex w-full items-center gap-3 rounded-xl px-3 py-2.5 text-left transition disabled:cursor-not-allowed ${box}`}
              >
                <span className={`flex h-8 w-8 shrink-0 items-center justify-center rounded-full text-sm font-semibold transition ${circle}`}>
                  {done ? (
                    <svg viewBox="0 0 20 20" fill="currentColor" className="h-4 w-4"><path fillRule="evenodd" clipRule="evenodd" d="M16.7 5.3a1 1 0 0 1 0 1.4l-7.5 7.5a1 1 0 0 1-1.4 0L3.3 9.7a1 1 0 1 1 1.4-1.4l3.8 3.8 6.8-6.8a1 1 0 0 1 1.4 0Z" /></svg>
                  ) : n}
                </span>
                <span className="hidden min-w-0 md:block">
                  <span className={`block truncate text-sm font-semibold ${title}`}>{s.title}</span>
                  <span className="hidden truncate text-xs text-stone-400 lg:block">{s.hint}</span>
                </span>
              </button>
            </li>
          );
        })}
      </ol>

      {step === 1 && <Step1Upload {...props} />}
      {step === 2 && <Step2AnswerKey {...props} />}
      {step === 3 && <Step3Matching {...props} />}
      {step === 4 && <Step4Grades {...props} />}
      {step === 5 && <Step5Outcomes {...props} />}
    </div>
  );
}

/** Adımların altındaki geri / ileri çubuğu. */
export function StepFooter({ onBack, children, backDisabled }: { onBack?: () => void; children: ReactNode; backDisabled?: boolean }) {
  return (
    <div className="mt-8 flex items-center justify-between border-t border-stone-100 pt-5">
      {onBack ? (
        <button className="btn-outline" onClick={onBack} disabled={backDisabled}>← Geri</button>
      ) : <span />}
      <div data-tour="adim-ileri" className="flex gap-2">{children}</div>
    </div>
  );
}

/** Adım kartının başlığı. */
export function StepHeader({ no, title, children, actions }: { no: number; title: string; children?: ReactNode; actions?: ReactNode }) {
  return (
    <div className="flex flex-wrap items-start justify-between gap-4">
      <div>
        <div className="text-xs font-semibold uppercase tracking-wider text-orange-600">Adım {no}</div>
        <h2 className="mt-1 text-lg">{title}</h2>
        {children && <p className="mt-1 max-w-2xl text-sm text-stone-500">{children}</p>}
      </div>
      {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
    </div>
  );
}
