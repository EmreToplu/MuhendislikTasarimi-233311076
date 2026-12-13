import { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../api/client";
import type { ReportFlow, ReportStatus, TermFlow } from "../api/types";
import { examTypeLabel } from "../lib/labels";
import { errorText, useConfirm, useToast } from "./feedback";
import { ErrorText, Modal } from "./ui";

// [RAPOR] Sınav raporu gönderim durumu: rozet ve gönder / revizyon iste işlemleri.

export const reportStatusLabel: Record<ReportStatus, string> = {
  Draft: "Taslak",
  Submitted: "Gönderildi",
  RevisionRequested: "Revizyon istendi",
};

const statusClass: Record<ReportStatus, string> = {
  Draft: "bg-stone-100 text-stone-600",
  Submitted: "bg-emerald-100 text-emerald-800",
  RevisionRequested: "bg-orange-100 text-orange-800",
};

const fmtDay = (iso?: string | null) => (iso ? new Date(iso).toLocaleDateString("tr-TR") : "");

/** Notun kısa hâli (kartlar için). */
export const shortNote = (note: string, max = 70) => (note.length > max ? note.slice(0, max).trimEnd() + "…" : note);

export function ReportStatusBadge({ status, submittedAt, className = "" }: { status?: ReportStatus; submittedAt?: string | null; className?: string }) {
  const st = status ?? "Draft";
  return (
    <span className={`badge ${statusClass[st]} ${className}`} title={st === "Draft" ? "Rapor bölüm başkanlığına gönderilmedi" : undefined}>
      {reportStatusLabel[st]}{st === "Submitted" && submittedAt ? ` · ${fmtDay(submittedAt)}` : ""}
    </span>
  );
}

/** Rapor sayfası başlığında: durum rozeti, revizyon notu ve rolüne göre işlem düğmeleri. */
export function ReportFlowPanel({ examId, flow }: { examId: number; flow: ReportFlow }) {
  const qc = useQueryClient();
  const toast = useToast();
  const confirm = useConfirm();
  const [askRevision, setAskRevision] = useState(false);
  const [note, setNote] = useState("");
  const refresh = async () => {
    await qc.invalidateQueries({ queryKey: ["report", String(examId)] });
    await qc.invalidateQueries({ queryKey: ["course"] });
    await qc.invalidateQueries({ queryKey: ["term-flow"] });
    await qc.invalidateQueries({ queryKey: ["report-inbox"] });
  };

  const submit = useMutation({
    mutationFn: () => api.post<ReportFlow>(`/exams/${examId}/report/submit`, {}),
    onSuccess: async () => { await refresh(); toast.success("Rapor bölüm başkanlığına gönderildi."); },
    onError: (e) => toast.error(errorText(e)),
  });
  const revise = useMutation({
    mutationFn: () => api.post<ReportFlow>(`/exams/${examId}/report/request-revision`, { note: note.trim() }),
    onSuccess: async () => { setAskRevision(false); setNote(""); await refresh(); toast.success("Revizyon isteği öğretim elemanına iletildi."); },
  });

  const onSubmit = async () => {
    const ok = await confirm({
      title: flow.status === "RevisionRequested" ? "Düzeltilen rapor yeniden gönderilsin mi?" : "Rapor gönderilsin mi?",
      message: "Rapor bölüm başkanlığına gönderilecek. Gönderdikten sonra yapılan değişiklikler raporu taslağa döndürür.",
      confirmText: "Gönder",
    });
    if (ok) submit.mutate();
  };

  return (
    <div className="no-print flex flex-col items-end gap-2">
      <div className="flex flex-wrap items-center justify-end gap-2">
        <ReportStatusBadge status={flow.status} submittedAt={flow.submittedAt} />
        {flow.canSubmit && (
          <button className="btn-primary" disabled={submit.isPending} onClick={onSubmit}>
            {submit.isPending ? "Gönderiliyor…" : flow.status === "RevisionRequested" ? "Düzeltip yeniden gönder" : "Bölüm Başkanlığına Gönder"}
          </button>
        )}
        {flow.canRequestRevision && <button className="btn-outline" onClick={() => { setNote(""); revise.reset(); setAskRevision(true); }}>Revizyon iste</button>}
      </div>
      {flow.status === "Draft" && flow.canSubmit && (
        <p className="max-w-xs text-right text-xs text-stone-500">Taslak rapor yalnızca dersi verenler tarafından görülür.</p>
      )}
      {flow.status === "RevisionRequested" && flow.reviewNote && (
        <div className="max-w-md rounded-xl border border-orange-200 bg-orange-50 px-3 py-2 text-sm text-orange-900">
          <div className="text-xs font-semibold uppercase tracking-wide text-orange-700">
            Revizyon notu{flow.reviewedBy ? ` · ${flow.reviewedBy}` : ""}{flow.reviewedAt ? ` · ${fmtDay(flow.reviewedAt)}` : ""}
          </div>
          <p className="mt-0.5 whitespace-pre-line">{flow.reviewNote}</p>
        </div>
      )}

      <Modal open={askRevision} title="Revizyon iste" onClose={() => setAskRevision(false)}
        footer={<>
          <button className="btn-outline" onClick={() => setAskRevision(false)}>Vazgeç</button>
          <button className="btn-primary" disabled={!note.trim() || revise.isPending} onClick={() => revise.mutate()}>{revise.isPending ? "Gönderiliyor…" : "Revizyon iste"}</button>
        </>}>
        <div className="space-y-2 text-left">
          <label className="text-sm text-stone-600" htmlFor="rev-note">Öğretim elemanından neyin düzeltilmesini istiyorsunuz?</label>
          <textarea id="rev-note" className="input min-h-[7rem] w-full" maxLength={1000} autoFocus value={note} onChange={(e) => setNote(e.target.value)} />
          <div className="text-right text-xs text-stone-400">{note.length}/1000</div>
          {revise.error && <ErrorText error={revise.error} />}
        </div>
      </Modal>
    </div>
  );
}

// ------------------------------------------------------------------ dönem değerlendirmesi raporu

/** [RAPOR] Dönem raporu durumu: sınav raporu rozetleri, gönder / revizyon iste. Ders kartında ve dönem sayfasında kullanılır. */
export function TermFlowPanel({ courseId, flow, compact = false }: { courseId: number; flow: TermFlow; compact?: boolean }) {
  const qc = useQueryClient();
  const toast = useToast();
  const confirm = useConfirm();
  const [askRevision, setAskRevision] = useState(false);
  const [note, setNote] = useState("");
  const refresh = async () => {
    await qc.invalidateQueries({ queryKey: ["term-flow", String(courseId)] });
    await qc.invalidateQueries({ queryKey: ["course", String(courseId)] });
    await qc.invalidateQueries({ queryKey: ["term-report", String(courseId)] });
    await qc.invalidateQueries({ queryKey: ["report-inbox"] });
  };
  const submit = useMutation({
    mutationFn: () => api.post<TermFlow>(`/courses/${courseId}/term-report/submit`, {}),
    onSuccess: async () => { await refresh(); toast.success("Dönem değerlendirmesi raporu gönderildi."); },
    onError: (e) => toast.error(errorText(e)),
  });
  const revise = useMutation({
    mutationFn: () => api.post<TermFlow>(`/courses/${courseId}/term-report/request-revision`, { note: note.trim() }),
    onSuccess: async () => { setAskRevision(false); setNote(""); await refresh(); toast.success("Revizyon isteği öğretim elemanına iletildi."); },
  });
  const onSubmit = async () => {
    const ok = await confirm({
      title: flow.status === "RevisionRequested" ? "Düzeltilen dönem raporu yeniden gönderilsin mi?" : "Dönem değerlendirmesi raporu gönderilsin mi?",
      message: "Bölüm başkanlığı ve dekanlık dönem notlarının özetini ve dönem raporunu görecek. Sonradan bir sınav raporu taslağa dönerse ya da dönem notları yeniden kesinleştirilirse dönem raporu da taslağa döner.",
      confirmText: "Gönder",
    });
    if (ok) submit.mutate();
  };

  return (
    <div className="no-print space-y-2">
      <div className="flex flex-wrap items-center gap-1.5">
        {flow.exams.map((e) => (
          <span key={e.id} className="inline-flex items-center gap-1 rounded-full border border-stone-200 px-2 py-0.5 text-[11px] text-stone-600" title={reportStatusLabel[e.status]}>
            <span className={`h-1.5 w-1.5 rounded-full ${e.completedStep < 5 ? "bg-stone-300" : e.status === "Submitted" ? "bg-emerald-500" : e.status === "RevisionRequested" ? "bg-orange-500" : "bg-amber-400"}`} />
            {e.title || examTypeLabel[e.type]}{e.sequence > 1 && !e.title ? ` ${e.sequence}` : ""}
            <span className="text-stone-400">{e.completedStep < 5 ? "devam ediyor" : reportStatusLabel[e.status].toLocaleLowerCase("tr")}</span>
          </span>
        ))}
      </div>
      <div className={`flex flex-wrap items-center gap-2 ${compact ? "" : "justify-end"}`}>
        <span className="text-xs text-stone-500">Dönem raporu:</span>
        <ReportStatusBadge status={flow.status} submittedAt={flow.submittedAt} />
        {flow.canSubmit && (
          <button className="btn-primary btn-sm" disabled={submit.isPending} onClick={onSubmit}>
            {submit.isPending ? "Gönderiliyor…" : flow.status === "RevisionRequested" ? "Düzeltip yeniden gönder" : "Dönem raporunu gönder"}
          </button>
        )}
        {flow.canRequestRevision && <button className="btn-outline btn-sm" onClick={() => { setNote(""); revise.reset(); setAskRevision(true); }}>Revizyon iste</button>}
      </div>
      {flow.blockReason && flow.status !== "Submitted" && <p className="text-xs text-stone-500">{flow.blockReason}</p>}
      {flow.status === "RevisionRequested" && flow.reviewNote && (
        <div className="rounded-xl border border-orange-200 bg-orange-50 px-3 py-2 text-sm text-orange-900">
          <div className="text-xs font-semibold uppercase tracking-wide text-orange-700">
            Revizyon notu{flow.reviewedBy ? ` · ${flow.reviewedBy}` : ""}{flow.reviewedAt ? ` · ${fmtDay(flow.reviewedAt)}` : ""}
          </div>
          <p className="mt-0.5 whitespace-pre-line">{compact ? shortNote(flow.reviewNote, 120) : flow.reviewNote}</p>
        </div>
      )}
      <Modal open={askRevision} title="Dönem raporu için revizyon iste" onClose={() => setAskRevision(false)}
        footer={<>
          <button className="btn-outline" onClick={() => setAskRevision(false)}>Vazgeç</button>
          <button className="btn-primary" disabled={!note.trim() || revise.isPending} onClick={() => revise.mutate()}>{revise.isPending ? "Gönderiliyor…" : "Revizyon iste"}</button>
        </>}>
        <div className="space-y-2 text-left">
          <label className="text-sm text-stone-600" htmlFor="term-rev-note">Öğretim elemanından neyin düzeltilmesini istiyorsunuz?</label>
          <textarea id="term-rev-note" className="input min-h-[7rem] w-full" maxLength={1000} autoFocus value={note} onChange={(e) => setNote(e.target.value)} />
          <div className="text-right text-xs text-stone-400">{note.length}/1000</div>
          {revise.error && <ErrorText error={revise.error} />}
        </div>
      </Modal>
    </div>
  );
}

/** [RAPOR] Dersin dönem raporu akışı (sorgu). */
export function useTermFlow(courseId: number | string | undefined, enabled = true) {
  return useQuery({
    queryKey: ["term-flow", String(courseId)],
    queryFn: () => api.get<TermFlow>(`/courses/${courseId}/term-report/flow`),
    enabled: enabled && courseId !== undefined,
    staleTime: 0,
  });
}
