// [RAPOR] Sürekli iyileştirme (MÜDEK): kararlaştırılan önlemler ve sonraki dönemdeki etkileri
import { usePageTour } from "../components/Tour";
import { useState } from "react";
import { Link, useParams } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, download } from "../api/client";
import type { Course } from "../api/types";
import type { ImprovementAction, ImprovementData, ImprovementStatus, SaveImprovement } from "../api/raporTypes";
import { errorText, useConfirm, useToast } from "../components/feedback";
import { Alert, ErrorText, Modal, PageHeader, Spinner } from "../components/ui";
import { examTypeLabel, fmt, parseNum, semesterLabel } from "../lib/labels";

const statusLabel: Record<ImprovementStatus, string> = { Planned: "Planlandı", Applied: "Uygulandı", Evaluated: "Değerlendirildi" };
const statusTone: Record<ImprovementStatus, string> = {
  Planned: "bg-amber-100 text-amber-800", Applied: "bg-sky-100 text-sky-800", Evaluated: "bg-emerald-100 text-emerald-800",
};
const STATUSES: ImprovementStatus[] = ["Planned", "Applied", "Evaluated"];

const toSave = (a: ImprovementAction, patch: Partial<SaveImprovement> = {}): SaveImprovement => ({
  examId: a.examId, outcomeCode: a.outcomeCode, problem: a.problem, action: a.action, status: a.status,
  effectNote: a.effectNote, baselineRate: a.baselineRate, followUpRate: a.followUpRate, ...patch,
});

export default function ImprovementPage() {
  usePageTour("iyilestirme");
  const { courseId } = useParams();
  const qc = useQueryClient();
  const toast = useToast();
  const confirm = useConfirm();
  const course = useQuery({ queryKey: ["course", courseId], queryFn: () => api.get<Course>(`/courses/${courseId}`) });
  const data = useQuery({ queryKey: ["improvement", courseId], queryFn: () => api.get<ImprovementData>(`/courses/${courseId}/improvement`), staleTime: 0 });
  const [editing, setEditing] = useState<ImprovementAction | "new" | null>(null);
  const [busy, setBusy] = useState<string | null>(null);

  const refresh = () => qc.invalidateQueries({ queryKey: ["improvement", courseId] });
  const update = useMutation({
    mutationFn: ({ a, patch }: { a: ImprovementAction; patch: Partial<SaveImprovement> }) =>
      api.put<ImprovementAction>(`/courses/${courseId}/improvement/${a.id}`, toSave(a, patch)),
    onSuccess: () => { refresh(); toast.success("Kayıt güncellendi."); },
    onError: (e) => toast.error(errorText(e)),
  });
  const remove = useMutation({
    mutationFn: (a: ImprovementAction) => api.del(`/courses/${courseId}/improvement/${a.id}`),
    onSuccess: () => { refresh(); toast.success("Kayıt silindi."); },
    onError: (e) => toast.error(errorText(e)),
  });

  if (data.isLoading || course.isLoading) return <Spinner />;
  if (data.error) return <ErrorText error={data.error} />;
  const c = course.data!;
  const d = data.data!;
  const open = d.actions.filter((a) => a.openFromPreviousTerm);

  const getReport = async (ext: "pdf" | "docx") => {
    setBusy(ext);
    try { await download(`/courses/${c.id}/improvement-report.${ext}`, `${c.code}_Iyilestirme_Raporu.${ext}`); }
    catch (e) { toast.error(errorText(e)); }
    finally { setBusy(null); }
  };

  const askDelete = async (a: ImprovementAction) => {
    if (await confirm({ title: "Kayıt silinsin mi?", message: "Bu iyileştirme kaydı kalıcı olarak silinir.", confirmText: "Sil", tone: "danger" })) remove.mutate(a);
  };

  return (
    <div className="space-y-6">
      <div>
        <Link to={`/ders/${c.id}`} className="no-print inline-flex items-center gap-1 text-sm text-stone-500 hover:text-stone-900"><span aria-hidden>←</span> {c.code} · {c.name}</Link>
        <PageHeader
          title="Sürekli iyileştirme"
          subtitle={`${d.courseCode} · ${d.courseName} · ${d.academicYear} ${semesterLabel[d.semester]} dönemi · MÜDEK kayıtları ders koduna bağlıdır`}
          actions={
            <>
              {(["pdf", "docx"] as const).map((x) => (
                <button key={x} className="btn-outline" disabled={busy !== null} onClick={() => getReport(x)}>{busy === x ? "Hazırlanıyor…" : `İyileştirme raporu (${x === "pdf" ? "PDF" : "Word"})`}</button>
              ))}
              <button className="btn-primary" onClick={() => setEditing("new")}>+ Önlem ekle</button>
            </>
          }
        />
      </div>

      {open.length > 0 && (
        <section className="card border-amber-200 p-5">
          <h2>Önceki dönemlerden açık önlemler</h2>
          <p className="text-xs text-stone-500">Bu ders kodunda daha önce kararlaştırılan ve henüz "Değerlendirildi" olmayan önlemler. Takip oranı, aynı çıktının bu dönemdeki başarı oranından otomatik önerilir.</p>
          <div className="mt-3 space-y-3">
            {open.map((a) => (
              <div key={a.id} className="rounded-xl border border-stone-200 p-3">
                <div className="flex flex-wrap items-center gap-2 text-xs text-stone-500">
                  <span className="font-medium text-stone-700">{a.academicYear} {semesterLabel[a.semester]}</span>
                  {a.outcomeCode && <span className="badge bg-orange-50 text-orange-700">{a.outcomeCode}</span>}
                  <span className={`badge ${statusTone[a.status]}`}>{statusLabel[a.status]}</span>
                </div>
                <p className="mt-1 text-sm text-stone-800"><b>Sorun:</b> {a.problem}</p>
                <p className="text-sm text-stone-800"><b>Önlem:</b> {a.action}</p>
                <div className="mt-2 flex flex-wrap items-center gap-3 text-sm">
                  <span className="text-stone-500">Başlangıç: <b className="tabular-nums text-stone-800">{a.baselineRate === null ? "—" : `%${fmt(a.baselineRate, 1)}`}</b></span>
                  <span className="text-stone-500">Bu dönem ({a.outcomeCode ?? "—"}): <b className="tabular-nums text-stone-800">{a.suggestedFollowUpRate === null ? "ölçülmedi" : `%${fmt(a.suggestedFollowUpRate, 1)}`}</b></span>
                  <div className="ml-auto flex gap-2">
                    {a.suggestedFollowUpRate !== null && !a.readOnly && (
                      <button className="btn-gold btn-sm" disabled={update.isPending}
                        onClick={() => update.mutate({ a, patch: { followUpRate: a.suggestedFollowUpRate, status: "Evaluated" } })}>
                        Takip oranını uygula ve değerlendirildi say
                      </button>
                    )}
                    {!a.readOnly && <button className="btn-outline btn-sm" onClick={() => setEditing(a)}>Düzenle</button>}
                  </div>
                </div>
              </div>
            ))}
          </div>
        </section>
      )}

      <section data-tour="iyilestirme-tablo" className="card p-5">
        <h2>Tüm kayıtlar</h2>
        {d.actions.length === 0 ? (
          <p className="mt-3 rounded-xl border border-dashed border-stone-200 py-8 text-center text-sm text-stone-400">
            Henüz kayıt yok. Sınav sonuçlarında tespit ettiğiniz bir sorun için alacağınız önlemi ekleyin; sonraki dönemde etkisi burada izlenir.
          </p>
        ) : (
          <div className="table-wrap mt-3">
            <table className="table">
              <thead><tr><th>Dönem</th><th>Çıktı</th><th>Sorun</th><th>Önlem</th><th>Karar</th><th>Durum</th><th className="text-right">Başlangıç → Takip</th><th>Etki</th><th /></tr></thead>
              <tbody>
                {d.actions.map((a) => {
                  const delta = a.baselineRate !== null && a.followUpRate !== null ? a.followUpRate - a.baselineRate : null;
                  return (
                    <tr key={a.id} className="align-top">
                      <td className="whitespace-nowrap">{a.academicYear}<div className="text-xs text-stone-400">{semesterLabel[a.semester]}{a.examLabel ? ` · ${a.examLabel.split(" ").pop()}` : ""}</div></td>
                      <td>{a.outcomeCode ? <span className="badge bg-orange-50 text-orange-700">{a.outcomeCode}</span> : "—"}</td>
                      <td className="max-w-[16rem] whitespace-normal">{a.problem}</td>
                      <td className="max-w-[16rem] whitespace-normal">{a.action}</td>
                      <td className="whitespace-nowrap text-xs text-stone-500">{a.decidedBy}<div>{new Date(a.decidedAt).toLocaleDateString("tr-TR")}</div></td>
                      <td>
                        <select className={`rounded-full border-0 px-2 py-1 text-xs font-medium ${statusTone[a.status]}`} value={a.status} disabled={update.isPending}
                          onChange={(e) => update.mutate({ a, patch: { status: e.target.value as ImprovementStatus } })} aria-label="Durum">
                          {STATUSES.map((s) => <option key={s} value={s}>{statusLabel[s]}</option>)}
                        </select>
                      </td>
                      <td className="whitespace-nowrap text-right tabular-nums">
                        {a.baselineRate === null ? "—" : `%${fmt(a.baselineRate, 1)}`} → {a.followUpRate === null ? "—" : `%${fmt(a.followUpRate, 1)}`}
                        {delta !== null && <div className={`text-xs ${delta >= 0 ? "text-emerald-700" : "text-red-600"}`}>{delta >= 0 ? "+" : ""}{fmt(delta, 1)} puan</div>}
                      </td>
                      <td className="max-w-[12rem] whitespace-normal text-stone-600">{a.effectNote || "—"}</td>
                      <td className="whitespace-nowrap text-right">
                        {a.readOnly ? <span className="text-xs text-stone-400">Salt okunur</span> : (
                          <>
                            <button className="btn-outline btn-sm" onClick={() => setEditing(a)}>Düzenle</button>{" "}
                            <button className="btn-danger btn-sm" onClick={() => askDelete(a)}>Sil</button>
                          </>
                        )}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <ActionModal key={editing === null ? "none" : editing === "new" ? "new" : editing.id} editing={editing} data={d}
        onClose={() => setEditing(null)} onSaved={() => { setEditing(null); refresh(); }} courseId={c.id} />
    </div>
  );
}

function ActionModal({ editing, data, onClose, onSaved, courseId }: {
  editing: ImprovementAction | "new" | null; data: ImprovementData; onClose: () => void; onSaved: () => void; courseId: number;
}) {
  const toast = useToast();
  const a = editing && editing !== "new" ? editing : null;
  const [form, setForm] = useState<SaveImprovement>(a ? toSave(a) : {
    examId: null, outcomeCode: null, problem: "", action: "", status: "Planned", effectNote: "", baselineRate: null, followUpRate: null,
  });
  const [base, setBase] = useState(a?.baselineRate == null ? "" : String(a.baselineRate).replace(".", ","));
  const [follow, setFollow] = useState(a?.followUpRate == null ? "" : String(a.followUpRate).replace(".", ","));
  const set = (patch: Partial<SaveImprovement>) => setForm((f) => ({ ...f, ...patch }));
  const rate = data.currentRates.find((r) => r.code === form.outcomeCode)?.rate;

  const save = useMutation({
    mutationFn: () => {
      const body = { ...form, baselineRate: parseNum(base), followUpRate: parseNum(follow) };
      return a ? api.put(`/courses/${courseId}/improvement/${a.id}`, body) : api.post(`/courses/${courseId}/improvement`, body);
    },
    onSuccess: () => { toast.success(a ? "Kayıt güncellendi." : "Önlem eklendi."); onSaved(); },
  });

  return (
    <Modal open={editing !== null} title={a ? "Önlemi düzenle" : "Yeni iyileştirme önlemi"} onClose={onClose} wide
      footer={<>
        <button className="btn-outline" onClick={onClose}>Vazgeç</button>
        <button className="btn-primary" disabled={save.isPending || !form.problem.trim() || !form.action.trim()} onClick={() => save.mutate()}>Kaydet</button>
      </>}>
      <div className="space-y-4">
        <div className="grid gap-3 sm:grid-cols-2">
          <label className="block">
            <span className="label">İlgili sınav (isteğe bağlı)</span>
            <select className="input" value={form.examId ?? ""} onChange={(e) => set({ examId: e.target.value ? Number(e.target.value) : null })} disabled={!!a}>
              <option value="">Seçilmedi</option>
              {data.exams.map((e) => <option key={e.id} value={e.id}>{examTypeLabel[e.type]}</option>)}
            </select>
          </label>
          <label className="block">
            <span className="label">Öğrenme çıktısı (isteğe bağlı)</span>
            <select className="input" value={form.outcomeCode ?? ""} onChange={(e) => set({ outcomeCode: e.target.value || null })}>
              <option value="">Seçilmedi</option>
              {data.outcomeCodes.map((c) => <option key={c} value={c}>{c}</option>)}
            </select>
            {rate !== undefined && <span className="mt-1 block text-xs text-stone-500">Bu dönemdeki başarı: %{fmt(rate, 1)}</span>}
          </label>
        </div>
        <label className="block">
          <span className="label">Sorun / tespit</span>
          <textarea className="input min-h-[4.5rem]" value={form.problem} onChange={(e) => set({ problem: e.target.value })} placeholder="Örn. ÖÇ3 başarısı %33; döngü sorularında çok sayıda öğrenci aynı yanlış şıkkı seçti." />
        </label>
        <label className="block">
          <span className="label">Alınan önlem</span>
          <textarea className="input min-h-[4.5rem]" value={form.action} onChange={(e) => set({ action: e.target.value })} placeholder="Örn. Döngü konusuna bir hafta ek süre ayrılacak; örnek soru çözümü artırılacak." />
        </label>
        <div className="grid gap-3 sm:grid-cols-3">
          <label className="block">
            <span className="label">Durum</span>
            <select className="input" value={form.status} onChange={(e) => set({ status: e.target.value as ImprovementStatus })}>
              {STATUSES.map((s) => <option key={s} value={s}>{statusLabel[s]}</option>)}
            </select>
          </label>
          <label className="block">
            <span className="label">Başlangıç başarı oranı (%)</span>
            <input className="input" inputMode="decimal" value={base} onChange={(e) => setBase(e.target.value)} placeholder="Boşsa sınavdan alınır" />
          </label>
          <label className="block">
            <span className="label">Takip başarı oranı (%)</span>
            <input className="input" inputMode="decimal" value={follow} onChange={(e) => setFollow(e.target.value)} placeholder="Sonraki dönem" />
          </label>
        </div>
        <label className="block">
          <span className="label">Etki notu</span>
          <textarea className="input min-h-[3.5rem]" value={form.effectNote} onChange={(e) => set({ effectNote: e.target.value })} placeholder="Önlemin sonraki dönemdeki etkisi" />
        </label>
        <ErrorText error={save.error} />
        {!a && <Alert kind="info">Karar veren öğretim elemanı ve tarih otomatik kaydedilir.</Alert>}
      </div>
    </Modal>
  );
}
