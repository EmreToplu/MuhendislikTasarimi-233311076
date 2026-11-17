import { useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { UploadResult } from "../../api/types";
import { useConfirm, useToast } from "../../components/feedback";
import { Alert, ErrorText, FileDrop } from "../../components/ui";
import { StepFooter, StepHeader, type StepProps } from "./ExamWizardPage";
import { clearDraft } from "./draft";

export default function Step1Upload({ exam, onDone }: StepProps) {
  const qc = useQueryClient();
  const toast = useToast();
  const confirm = useConfirm();
  const isMc = exam.method !== "OpenEnded"; // [SINAV] çoktan seçmeli ve karma optik dosya kullanır
  const [optical, setOptical] = useState<File | null>(null);
  const [classList, setClassList] = useState<File | null>(null);
  const [qFiles, setQFiles] = useState<File[]>([]); // [YZ] isteğe bağlı soru dosyaları (_A.docx / _A.pdf)

  const alreadyUploaded = exam.completedStep >= 1;
  const hasNewFiles = Boolean(classList || optical);
  const canUpload = Boolean(classList && (!isMc || optical));

  const upload = useMutation({
    mutationFn: () => {
      const fd = new FormData();
      if (optical) fd.append("optical", optical);
      if (classList) fd.append("classList", classList);
      qFiles.forEach((f) => fd.append("questionFiles", f)); // [YZ]
      return api.post<UploadResult>(`/exams/${exam.id}/upload`, fd);
    },
    onSuccess: async (r) => {
      setOptical(null);
      setClassList(null);
      setQFiles([]);
      // Yeni dosyalar sonraki adımların taslaklarını geçersiz kılar
      ["answer-key", "matching", "grades"].forEach((k) => clearDraft(`${exam.id}:${k}`));
      qc.removeQueries({ queryKey: ["answer-key", exam.id] });
      qc.removeQueries({ queryKey: ["matching", exam.id] });
      qc.removeQueries({ queryKey: ["grades", exam.id] });

      const summary = isMc
        ? `${r.studentCount} öğrenci, ${r.opticalRecordCount} optik kaydı, ${r.answerKeyCount} cevap anahtarı ve ${r.detectedQuestionCount} soru okundu.`
        : `${r.studentCount} öğrenci okundu.`;

      const warnings = [r.examTypeWarning, ...r.warnings].filter(Boolean) as string[];
      if (warnings.length > 0) {
        await qc.invalidateQueries({ queryKey: ["exam", String(exam.id)] });
        const go = await confirm({
          title: "Dosyalar okundu, ancak kontrol edin",
          message: (
            <div className="space-y-3">
              <p>{summary}</p>
              {warnings.map((w) => <Alert key={w} kind="warning">{w}</Alert>)}
            </div>
          ),
          confirmText: "Yine de devam et",
          cancelText: "Dosyaları değiştir",
        });
        if (go) await onDone();
        return;
      }
      toast.success(summary);
      await onDone();
    },
  });

  return (
    <div className="card p-6 sm:p-8">
      <StepHeader no={1} title="Dosya Yükleme">
        {isMc
          ? "Optik okuyucunun ürettiği .txt dosyasını ve sınıf listesini (.xlsx) seçin ya da kutulara sürükleyip bırakın."
          : "Sınıf listesini (.xlsx) seçin ya da kutuya sürükleyip bırakın. Puanları 4. adımda soru soru gireceksiniz."}
      </StepHeader>

      <div className={`mt-6 grid gap-4 ${isMc ? "md:grid-cols-2" : "max-w-xl"}`}>
        {isMc && (
          <FileDrop label="Optik dosyası" accept=".txt,.dat" file={optical} onFile={setOptical}
            hint="Optik okuyucu çıktısı (.txt)" existing={exam.opticalFileName} />
        )}
        <FileDrop label="Sınıf listesi" accept=".xlsx" file={classList} onFile={setClassList}
          hint="1. sütun Öğrenci No, 2. sütun Ad Soyad (.xlsx)" existing={exam.classListFileName} />
      </div>

      {/* [YZ] İsteğe bağlı soru dosyaları: 2. adımda YZ ile cevap anahtarı çıkarmak için */}
      <div className="mt-4 rounded-2xl border border-stone-200 p-4">
        <label className="text-sm font-semibold text-stone-900">Soru dosyaları (isteğe bağlı)</label>
        <p className="mt-0.5 text-xs text-stone-500">
          Kitapçık başına bir PDF ya da Word dosyası; dosya adı kitapçığı belirtmeli: <code>sinav_A.docx</code>, <code>sinav_B.pdf</code>. 2. adımda yapay zekâ ile cevap anahtarı çıkarmak için kullanılır.
        </p>
        <input type="file" multiple accept=".pdf,.docx" className="mt-2 text-sm"
          onChange={(e) => { setQFiles(Array.from(e.target.files ?? [])); }} />
        {qFiles.length > 0 && <p className="mt-1 text-xs text-orange-600">{qFiles.map((f) => f.name).join(", ")} • yüklenmeyi bekliyor</p>}
      </div>

      {alreadyUploaded && hasNewFiles && (
        <div className="mt-4 space-y-2">
          <Alert kind="warning">Dosyaları yeniden yüklerseniz bu sınavın cevap anahtarı, eşleştirme ve not düzenlemeleri sıfırlanır.</Alert>
          {!canUpload && <Alert kind="info">Yeniden yüklemek için {isMc ? "iki dosyayı da" : "sınıf listesini"} seçin.</Alert>}
        </div>
      )}
      {alreadyUploaded && !hasNewFiles && exam.examTypeWarning && (
        <div className="mt-4"><Alert kind="warning">{exam.examTypeWarning}</Alert></div>
      )}

      <div className="mt-4"><ErrorText error={upload.error} /></div>

      <StepFooter>
        {hasNewFiles || !alreadyUploaded ? (
          <button className="btn-primary" disabled={!canUpload || upload.isPending} onClick={() => upload.mutate()}>
            {upload.isPending ? "Dosyalar okunuyor…" : "Yükle ve İlerle →"}
          </button>
        ) : (
          <button className="btn-primary" onClick={() => onDone()}>İleri →</button>
        )}
      </StepFooter>
    </div>
  );
}
