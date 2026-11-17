import { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { AcademicTerm, TermStatus } from "../../api/rolesTypes";
import type { Semester } from "../../api/types";
import { ErrorText, Spinner } from "../../components/ui";
import { errorText, useConfirm, useToast } from "../../components/feedback";
import { currentAcademicYear, semesterLabel, termStatusLabel } from "../../lib/labels";

const SEMESTERS: Semester[] = ["Guz", "Bahar", "Yaz"];
const badge: Record<TermStatus, string> = {
  Open: "bg-emerald-100 text-emerald-800",
  Closed: "bg-amber-100 text-amber-800",
  Archived: "bg-stone-200 text-stone-600",
};
const dt = (s: string | null) => (s ? new Date(s).toLocaleDateString("tr-TR") : "—");

/** Önümüzdeki yıldan geriye doğru akademik yıllar. */
function yearChoices(): string[] {
  const start = Number(currentAcademicYear().slice(0, 4));
  return Array.from({ length: 8 }, (_, i) => `${start + 1 - i}-${start + 2 - i}`);
}

/** [ROLLER] Dekanlık: akademik dönemleri aç / kapat / arşivle. Kapalı ve arşivli dönemde sınav yazma işlemleri engellenir. */
export default function TermsTab() {
  const qc = useQueryClient();
  const toast = useToast();
  const confirm = useConfirm();
  const [year, setYear] = useState(currentAcademicYear());
  const [semester, setSemester] = useState<Semester>("Guz");

  const terms = useQuery({ queryKey: ["admin-terms"], queryFn: () => api.get<AcademicTerm[]>("/admin/terms") });
  const refresh = () => qc.invalidateQueries({ queryKey: ["admin-terms"] });

  const open = useMutation({
    mutationFn: () => api.post<AcademicTerm>("/admin/terms", { year, semester }),
    onSuccess: () => { toast.success(`${year} ${semesterLabel[semester]} dönemi açıldı.`); refresh(); },
    onError: (e) => toast.error(errorText(e)),
  });
  const setStatus = useMutation({
    mutationFn: ({ id, status }: { id: number; status: TermStatus }) => api.put<AcademicTerm>(`/admin/terms/${id}/status`, { status }),
    onSuccess: (t) => { toast.success(`${t.year} ${semesterLabel[t.semester]} dönemi: ${termStatusLabel[t.status].toLowerCase()}.`); refresh(); },
    onError: (e) => toast.error(errorText(e)),
  });

  const change = async (t: AcademicTerm, status: TermStatus) => {
    const name = `${t.year} ${semesterLabel[t.semester]} dönemi`;
    if (status === "Closed") {
      const ok = await confirm({
        title: `${name} kapatılsın mı?`,
        message: "Kapalı dönemde yeni sınav oluşturulamaz ve notlar değiştirilemez. Dilerseniz dönemi daha sonra yeniden açabilirsiniz.",
        confirmText: "Dönemi kapat", tone: "danger",
      });
      if (!ok) return;
    } else if (status === "Archived") {
      const ok = await confirm({
        title: `${name} arşivlensin mi?`,
        message: "Arşivlenen dönem yalnızca görüntülenebilir ve yeniden açılamaz. Bu işlem geri alınamaz.",
        confirmText: "Arşivle", tone: "danger",
      });
      if (!ok) return;
    }
    setStatus.mutate({ id: t.id, status });
  };

  return (
    <div className="card p-6">
      <h2>Akademik dönemler</h2>
      <p className="mt-1 text-sm text-stone-600">
        Yeni ders yalnızca <b>açık</b> döneme eklenebilir. <b>Kapalı</b> ya da <b>arşivli</b> dönemdeki derslerde sınav oluşturma ve not değiştirme engellenir;
        arşivli dönem yalnızca görüntülenir.
      </p>

      <div className="mt-4 flex flex-wrap items-end gap-3 rounded-xl border border-stone-200 bg-stone-50/60 p-4">
        <div>
          <label className="label">Akademik yıl</label>
          <select className="input" value={year} onChange={(e) => setYear(e.target.value)}>
            {yearChoices().map((y) => <option key={y} value={y}>{y}</option>)}
          </select>
        </div>
        <div>
          <label className="label">Dönem</label>
          <select className="input" value={semester} onChange={(e) => setSemester(e.target.value as Semester)}>
            {SEMESTERS.map((s) => <option key={s} value={s}>{semesterLabel[s]}</option>)}
          </select>
        </div>
        <button className="btn-primary" disabled={open.isPending} onClick={() => open.mutate()}>+ Dönemi aç</button>
      </div>

      <div className="mt-4"><ErrorText error={terms.error} /></div>
      {terms.isLoading ? <Spinner /> : (
        <div className="mt-3 overflow-x-auto">
          <table className="table">
            <thead>
              <tr>
                <th>Akademik yıl</th>
                <th>Dönem</th>
                <th>Durum</th>
                <th>Açılış</th>
                <th>Kapanış</th>
                <th>Arşiv</th>
                <th>Ders</th>
                <th className="text-right">İşlem</th>
              </tr>
            </thead>
            <tbody>
              {terms.data!.map((t) => (
                <tr key={t.id}>
                  <td className="font-medium">{t.year}</td>
                  <td>{semesterLabel[t.semester]}</td>
                  <td><span className={`badge ${badge[t.status]}`}>{termStatusLabel[t.status]}</span></td>
                  <td>{dt(t.openedAt)}</td>
                  <td>{dt(t.closedAt)}</td>
                  <td>{dt(t.archivedAt)}</td>
                  <td>{t.courseCount}</td>
                  <td className="text-right">
                    <div className="flex justify-end gap-2">
                      {t.status === "Open" && <button className="btn-outline btn-sm" disabled={setStatus.isPending} onClick={() => change(t, "Closed")}>Kapat</button>}
                      {t.status === "Closed" && <button className="btn-outline btn-sm" disabled={setStatus.isPending} onClick={() => change(t, "Open")}>Yeniden aç</button>}
                      {t.status !== "Archived" && <button className="btn-danger btn-sm" disabled={setStatus.isPending} onClick={() => change(t, "Archived")}>Arşivle</button>}
                      {t.status === "Archived" && <span className="text-xs text-stone-400">Yalnızca görüntülenir</span>}
                    </div>
                  </td>
                </tr>
              ))}
              {terms.data!.length === 0 && <tr><td colSpan={8} className="py-8 text-center text-stone-500">Henüz dönem tanımlı değil.</td></tr>}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}
