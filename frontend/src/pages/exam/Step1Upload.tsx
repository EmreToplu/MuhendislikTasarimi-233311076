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

      <div data-tour="sinav-dosyalar" className={`mt-6 grid gap-4 ${isMc ? "md:grid-cols-2" : "max-w-xl"}`}>
        {isMc && (
          <FileDrop label="Optik dosyası" accept=".txt,.dat" file={optical} onFile={setOptical}
            hint="Optik okuyucu çıktısı (.txt)" existing={exam.opticalFileName} />
        )}
        <FileDrop label="Sınıf listesi" accept=".xlsx" file={classList} onFile={setClassList}
          hint="1. sütun Öğrenci No, 2. sütun Ad Soyad (.xlsx)" existing={exam.classListFileName} />
      </div>

      {/* [YZ] İsteğe bağlı soru dosyaları: 2. adımda YZ ile cevap anahtarı çıkarmak için (veritabanına kaydedilmez) */}
      <div data-tour="sinav-soru-dosya" className={`mt-4 ${isMc ? "" : "max-w-xl"}`}>
        <QuestionFilesDrop files={qFiles} onChange={setQFiles} />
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

/**
 * İsteğe bağlı soru dosyaları (kitapçık başına bir PDF/Word, ad …_A.pdf). Diğer dosya kutularıyla aynı görünümde,
 * birden fazla dosya seçilebilir. Dosyalar sunucuda yalnızca sınav girişi süresince bellekte tutulur, kaydedilmez.
 */
function QuestionFilesDrop({ files, onChange }: { files: File[]; onChange: (f: File[]) => void }) {
  const [over, setOver] = useState(false);
  const ok = (f: File) => /\.(pdf|docx)$/i.test(f.name);
  const add = (list: FileList | null) => {
    const next = [...files];
    Array.from(list ?? []).filter(ok).forEach((f) => {
      const i = next.findIndex((x) => x.name === f.name);
      if (i >= 0) next[i] = f; else next.push(f);
    });
    onChange(next);
  };
  return (
    <div>
      <label
        onDragOver={(e) => { e.preventDefault(); setOver(true); }}
        onDragLeave={() => setOver(false)}
        onDrop={(e) => { e.preventDefault(); setOver(false); add(e.dataTransfer.files); }}
        className={`group flex cursor-pointer items-center gap-4 rounded-2xl border-2 border-dashed px-5 py-4 transition ${
          over ? "border-orange-400 bg-orange-50" : "border-stone-300 bg-stone-50/50 hover:border-orange-300 hover:bg-orange-50/40"}`}>
        <span className="flex h-11 w-11 shrink-0 items-center justify-center rounded-xl bg-white text-stone-400 shadow-sm ring-1 ring-stone-200 group-hover:text-orange-500">
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-5 w-5" aria-hidden>
            <path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8zM14 3v5h5M9 13h6M9 17h4" />
          </svg>
        </span>
        <span className="min-w-0 flex-1">
          <span className="flex items-center gap-2">
            <span className="text-sm font-semibold text-stone-900">Soru dosyaları</span>
            <span className="rounded-full bg-stone-100 px-2 py-0.5 text-[11px] font-medium text-stone-500">isteğe bağlı</span>
          </span>
          <span className="mt-0.5 block text-xs text-stone-500">
            Cevap anahtarını yapay zekâyla çıkarmak için. Kitapçık başına bir PDF ya da Word; ad kitapçıkla bitmeli: sinav_A.pdf, sinav_B.docx
          </span>
        </span>
        <span className="shrink-0 text-xs font-medium text-orange-700">Dosya seç</span>
        <input type="file" multiple accept=".pdf,.docx" className="sr-only" onChange={(e) => { add(e.target.files); e.target.value = ""; }} />
      </label>
      {files.length > 0 && (
        <div className="mt-2 flex flex-wrap gap-2">
          {files.map((f) => (
            <span key={f.name} className="inline-flex items-center gap-1.5 rounded-full bg-orange-50 py-1 pl-3 pr-1.5 text-xs text-orange-800 ring-1 ring-orange-200">
              {f.name}
              <button type="button" aria-label={`${f.name} kaldır`} onClick={() => onChange(files.filter((x) => x !== f))}
                className="rounded-full p-0.5 text-orange-500 hover:bg-orange-100 hover:text-orange-700">
                <svg viewBox="0 0 20 20" fill="currentColor" className="h-3.5 w-3.5"><path d="M6.28 5.22a.75.75 0 0 0-1.06 1.06L8.94 10l-3.72 3.72a.75.75 0 1 0 1.06 1.06L10 11.06l3.72 3.72a.75.75 0 1 0 1.06-1.06L11.06 10l3.72-3.72a.75.75 0 0 0-1.06-1.06L10 8.94z" /></svg>
              </button>
            </span>
          ))}
        </div>
      )}
      <p className="mt-1.5 text-[11px] text-stone-400">Soru dosyaları kaydedilmez; yalnızca bu sınav girişi sırasında kullanılır.</p>
    </div>
  );
}
