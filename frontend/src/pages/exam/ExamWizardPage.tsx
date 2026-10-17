import { useEffect, useState } from "react";
import { Link, useParams } from "react-router-dom";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { Exam } from "../../api/types";
import { ErrorText, Spinner } from "../../components/ui";
import { examTypeLabel, methodLabel } from "../../lib/labels";
import Step1Upload from "./Step1Upload";
import Step2AnswerKey from "./Step2AnswerKey";
import Step3Matching from "./Step3Matching";
import Step4Grades from "./Step4Grades";
import Step5Outcomes from "./Step5Outcomes";

export interface StepProps {
  exam: Exam;
  /** Adım kaydedildi → sınavı tazele ve sonraki adıma geç. */
  onDone: () => void;
  onBack: () => void;
}

const STEPS = [
  { title: "Dosya Yükleme", hint: "Optik dosyası ve sınıf listesi" },
  { title: "Cevap Anahtarı", hint: "Kitapçığa göre doğru şıklar" },
  { title: "Veri Eşleştirme", hint: "Öğrenci ↔ optik kaydı" },
  { title: "Not Düzenleme", hint: "Puan, bonus, proje notu" },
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

  // İlk açılışta kalınan adımdan devam et
  useEffect(() => {
    if (exam.data && step === null) setStep(Math.min(exam.data.completedStep + 1, 5));
  }, [exam.data, step]);

  if (exam.isLoading || step === null) return <Spinner />;
  if (exam.error) return <ErrorText error={exam.error} />;
  const e = exam.data!;
  const steps = e.method === "MultipleChoice" ? STEPS : OPEN_STEPS;

  const refresh = async () => {
    await qc.invalidateQueries({ queryKey: ["exam", examId] });
    qc.invalidateQueries({ queryKey: ["course", String(e.courseId)] });
  };

  const goNext = async () => {
    await refresh();
    setStep((s) => Math.min((s ?? 1) + 1, 5));
    window.scrollTo({ top: 0, behavior: "smooth" });
  };
  const goBack = () => setStep((s) => Math.max((s ?? 1) - 1, 1));

  const props: StepProps = { exam: e, onDone: goNext, onBack: goBack };

  return (
    <div>
      <Link to={`/ders/${e.courseId}`} className="text-sm text-stone-500 hover:underline">← {e.courseCode} · {e.courseName}</Link>
      <div className="mb-6 mt-1 flex flex-wrap items-baseline gap-3">
        <h1>{examTypeLabel[e.type]} Sınavı Girişi</h1>
        <span className="badge bg-stone-200 text-stone-700">{methodLabel[e.method]}</span>
        {e.completedStep >= 5 && (
          <Link to={`/sinav/${e.id}/rapor`} className="btn-outline btn-sm ml-auto">Raporu gör →</Link>
        )}
      </div>

      {/* Adım göstergesi: tamamlanmamış adıma atlanamaz */}
      <ol className="mb-8 grid grid-cols-5 gap-2">
        {steps.map((s, i) => {
          const n = i + 1;
          const done = e.completedStep >= n;
          const reachable = n <= e.completedStep + 1;
          const active = n === step;
          return (
            <li key={n}>
              <button
                type="button"
                disabled={!reachable}
                onClick={() => setStep(n)}
                className={`flex w-full flex-col items-start rounded-lg border-b-4 px-2 pb-2 pt-1 text-left transition disabled:cursor-not-allowed ${
                  active ? "border-brand-gold" : done ? "border-emerald-500" : "border-stone-200"
                } ${reachable && !active ? "hover:bg-stone-100" : ""}`}
              >
                <span className="flex items-center gap-2">
                  <span className={`flex h-7 w-7 items-center justify-center rounded-full text-sm font-semibold ${
                    active ? "bg-brand-gold text-brand-dark" : done ? "bg-emerald-500 text-white" : "bg-stone-200 text-stone-500"
                  }`}>
                    {done && !active ? "✓" : n}
                  </span>
                  <span className={`hidden text-sm font-semibold md:inline ${reachable ? "text-brand-dark" : "text-stone-400"}`}>{s.title}</span>
                </span>
                <span className="mt-1 hidden text-xs text-stone-500 lg:block">{s.hint}</span>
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
export function StepFooter({ onBack, children, backDisabled }: { onBack?: () => void; children: React.ReactNode; backDisabled?: boolean }) {
  return (
    <div className="mt-6 flex items-center justify-between border-t border-stone-200 pt-4">
      {onBack ? (
        <button className="btn-outline" onClick={onBack} disabled={backDisabled}>← Geri</button>
      ) : <span />}
      <div className="flex gap-2">{children}</div>
    </div>
  );
}
