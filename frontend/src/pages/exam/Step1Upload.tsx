import { useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { UploadResult } from "../../api/types";
import { Alert, ErrorText, FileDrop } from "../../components/ui";
import { StepFooter, type StepProps } from "./ExamWizardPage";

export default function Step1Upload({ exam, onDone }: StepProps) {
  const qc = useQueryClient();
  const isMc = exam.method === "MultipleChoice";
  const [optical, setOptical] = useState<File | null>(null);
  const [classList, setClassList] = useState<File | null>(null);
  const [result, setResult] = useState<UploadResult | null>(null);

  const alreadyUploaded = exam.completedStep >= 1;
  const hasNewFiles = Boolean(classList || optical);
  const canUpload = Boolean(classList && (!isMc || optical));

  const upload = useMutation({
    mutationFn: () => {
      const fd = new FormData();
      if (optical) fd.append("optical", optical);
      if (classList) fd.append("classList", classList);
      return api.post<UploadResult>(`/exams/${exam.id}/upload`, fd);
    },
    onSuccess: (r) => {
      setResult(r);
      setOptical(null);
      setClassList(null);
      qc.invalidateQueries({ queryKey: ["exam", String(exam.id)] });
    },
  });

  return (
    <div className="card p-6">
      <h2>1. Dosya Yükleme</h2>
      <p className="mt-1 text-sm text-stone-600">
        {isMc
          ? "Optik okuyucunun ürettiği .txt dosyasını ve sınıf listesini (.xlsx) seçin. İkisi de yüklenmeden ilerlenemez."
          : "Sınıf listesini (.xlsx) seçin. Puanları 4. adımda soru soru gireceksiniz."}
      </p>

      <div className={`mt-5 grid gap-4 ${isMc ? "md:grid-cols-2" : "max-w-md"}`}>
        {isMc && (
          <FileDrop label="Optik dosyası (.txt)" accept=".txt,.dat,text/plain" file={optical} onFile={setOptical}
            hint="Optik okuyucu çıktısı" existing={exam.opticalFileName} />
        )}
        <FileDrop label="Sınıf listesi (.xlsx)" accept=".xlsx" file={classList} onFile={setClassList}
          hint="1. sütun Öğrenci No, 2. sütun Ad Soyad" existing={exam.classListFileName} />
      </div>

      {alreadyUploaded && hasNewFiles && (
        <div className="mt-4 space-y-2">
          <Alert kind="warning">Dosyaları yeniden yüklerseniz bu sınavın cevap anahtarı, eşleştirme ve not düzenlemeleri sıfırlanır.</Alert>
          {!canUpload && <Alert kind="info">Yeniden yüklemek için {isMc ? "iki dosyayı da" : "sınıf listesini"} seçin.</Alert>}
        </div>
      )}

      {result && (
        <div className="mt-5 space-y-3">
          <Alert kind="success">
            Dosyalar okundu: <b>{result.studentCount}</b> öğrenci
            {isMc && (
              <>
                , <b>{result.opticalRecordCount}</b> optik kaydı, <b>{result.answerKeyCount}</b> cevap anahtarı satırı,{" "}
                <b>{result.detectedQuestionCount}</b> soru. Dosya kodlaması: {result.encodingName}.
              </>
            )}
          </Alert>
          {result.examTypeWarning && <Alert kind="warning">{result.examTypeWarning}</Alert>}
          {result.warnings.map((w) => <Alert key={w} kind="warning">{w}</Alert>)}
        </div>
      )}
      {!result && exam.examTypeWarning && alreadyUploaded && !hasNewFiles && (
        <div className="mt-5"><Alert kind="warning">{exam.examTypeWarning}</Alert></div>
      )}

      <div className="mt-4"><ErrorText error={upload.error} /></div>

      <StepFooter>
        {hasNewFiles || !alreadyUploaded ? (
          <button className="btn-primary" disabled={!canUpload || upload.isPending} onClick={() => upload.mutate()}>
            {upload.isPending ? "Dosyalar okunuyor…" : "Yükle ve Oku"}
          </button>
        ) : (
          <button className="btn-primary" onClick={onDone}>İleri →</button>
        )}
      </StepFooter>
    </div>
  );
}
