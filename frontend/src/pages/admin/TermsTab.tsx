import { useEffect, useMemo, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { TermStatus } from "../../api/rolesTypes";
import type { Semester } from "../../api/types";
import { Alert, ErrorText, Spinner } from "../../components/ui";
import { errorText, useConfirm, useToast } from "../../components/feedback";
import { currentAcademicYear, semesterLabel, termStatusLabel } from "../../lib/labels";

/** Bir bölümün seçili yıl/yarıyıl dönemi (kaydı yoksa Açık). */
interface TermDepartment {
  departmentId: number;
  departmentName: string;
  departmentCode: string;
  termId: number | null;
  status: TermStatus;
  closedAt: string | null;
  archivedAt: string | null;
  courseCount: number;
}
interface BulkResult { changed: number; skipped: string[] }

const SEMESTERS: Semester[] = ["Guz", "Bahar", "Yaz"];
const badge: Record<TermStatus, string> = {
  Open: "bg-emerald-100 text-emerald-800",
  Closed: "bg-stone-200 text-stone-700",
  Archived: "bg-stone-800 text-white",
};

/** Yıl seçenekleri: içinde bulunulan akademik yılın 3 yıl öncesinden 5 yıl sonrasına (2026-2027'de 2023-2024 … 2031-2032). */
function yearOptions(): string[] {
  const start = Number(currentAcademicYear().split("-")[0]);
  return Array.from({ length: 9 }, (_, i) => `${start - 3 + i}-${start - 2 + i}`);
}

/**
 * [ROLLER] Dönemler (Dekanlık Yönetimi). Her bölüm için ayrı açılıp kapatılır; varsayılan olarak tüm dönemler açıktır.
 * Bölümler listelenir, birden fazla bölüm seçilip toplu açılabilir, kapatılabilir ya da arşivlenebilir. Yaz dönemi de açılabilir.
 */
export default function TermsTab() {
  const qc = useQueryClient();
  const toast = useToast();
  const confirm = useConfirm();
  const [year, setYear] = useState(currentAcademicYear());
  const [semester, setSemester] = useState<Semester>("Guz");
  const [selected, setSelected] = useState<Set<number>>(new Set());
  const [result, setResult] = useState<BulkResult | null>(null);

  const terms = useQuery({
    queryKey: ["admin-terms", year, semester],
    queryFn: () => api.get<TermDepartment[]>(`/admin/terms?year=${encodeURIComponent(year)}&semester=${semester}`),
  });
  useEffect(() => { setSelected(new Set()); setResult(null); }, [year, semester]);

  const rows = terms.data ?? [];
  const allChecked = rows.length > 0 && rows.every((r) => selected.has(r.departmentId));
  const toggle = (id: number, on: boolean) => setSelected((s) => { const n = new Set(s); if (on) n.add(id); else n.delete(id); return n; });

  const bulk = useMutation({
    mutationFn: (status: TermStatus) => api.post<BulkResult>("/admin/terms/bulk", {
      year, semester, departmentIds: [...selected], status, reason: null,
    }),
    onSuccess: (r, status) => {
      toast.success(`${r.changed} bölümün ${semesterLabel[semester]} dönemi ${termStatusLabel[status].toLowerCase()} yapıldı.`);
      setResult(r);
      setSelected(new Set());
      qc.invalidateQueries({ queryKey: ["admin-terms"] });
      qc.invalidateQueries({ queryKey: ["dept-overview"] });
      qc.invalidateQueries({ queryKey: ["dept-report"] });
    },
    onError: (e) => toast.error(errorText(e)),
  });

  const act = async (status: TermStatus) => {
    if (selected.size === 0) return;
    if (status !== "Open") {
      const ok = await confirm({
        title: status === "Closed" ? "Seçili bölümlerin dönemi kapatılsın mı?" : "Seçili bölümlerin dönemi arşivlensin mi?",
        message: status === "Closed"
          ? "Kapalı dönemde yeni sınav oluşturulamaz ve notlar değiştirilemez. Dönemi daha sonra yeniden açabilirsiniz."
          : "Arşivlenen dönem yalnızca görüntülenebilir ve yeniden açılamaz. Bu işlem geri alınamaz.",
        confirmText: status === "Closed" ? "Dönemi kapat" : "Arşivle", tone: "danger",
      });
      if (!ok) return;
    }
    bulk.mutate(status);
  };

  const yOpts = useMemo(() => {
    const o = yearOptions();
    return o.includes(year) ? o : [year, ...o];
  }, [year]);

  return (
    <div className="card space-y-5 p-6">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h2>Dönemler</h2>
          <p className="mt-1 text-sm text-stone-600">
            Her bölümün dönemi ayrı ayrı açılıp kapatılır. Kayıtsız dönemler varsayılan olarak açıktır. Birden fazla bölüm seçip toplu işlem yapabilirsiniz.
          </p>
        </div>
        <div data-tour="donem-sec" className="flex flex-wrap items-end gap-3">
          <div>
            <label className="label">Akademik yıl</label>
            <select className="input w-auto" value={year} onChange={(e) => setYear(e.target.value)}>
              {yOpts.map((y) => <option key={y} value={y}>{y}</option>)}
            </select>
          </div>
          <div>
            <label className="label">Dönem</label>
            <div className="inline-flex rounded-lg border border-stone-200 bg-stone-50 p-0.5">
              {SEMESTERS.map((s) => (
                <button key={s} onClick={() => setSemester(s)}
                  className={`rounded-md px-3 py-1.5 text-sm font-medium ${semester === s ? "bg-brand-gold text-white shadow-sm" : "text-stone-600"}`}>
                  {semesterLabel[s]}
                </button>
              ))}
            </div>
          </div>
        </div>
      </div>

      <div data-tour="donem-toplu" className="flex flex-wrap items-center gap-2 rounded-lg bg-stone-50 px-3 py-2">
        <span className="text-sm text-stone-600">{selected.size > 0 ? `${selected.size} bölüm seçili` : "Seçmek için bölüm satırına tıklayın"}</span>
        {rows.length > 0 && (
          <button className="text-sm font-medium text-orange-700 hover:underline"
            onClick={() => setSelected(allChecked ? new Set() : new Set(rows.map((r) => r.departmentId)))}>
            {allChecked ? "Seçimi kaldır" : "Tümünü seç"}
          </button>
        )}
        <span className="flex-1" />
        <button className="btn-outline btn-sm" disabled={selected.size === 0 || bulk.isPending} onClick={() => act("Open")}>Seçilenleri aç</button>
        <button className="btn-outline btn-sm" disabled={selected.size === 0 || bulk.isPending} onClick={() => act("Closed")}>Seçilenleri kapat</button>
        <button className="btn-outline btn-sm" disabled={selected.size === 0 || bulk.isPending} onClick={() => act("Archived")}>Seçilenleri arşivle</button>
      </div>

      {result && result.skipped.length > 0 && (
        <Alert kind="warning">
          <div className="space-y-1">
            <p>{result.skipped.length} bölüm değiştirilmedi:</p>
            <ul className="list-disc pl-5">{result.skipped.map((x) => <li key={x}>{x}</li>)}</ul>
          </div>
        </Alert>
      )}

      {terms.isLoading ? <Spinner /> : terms.error ? <ErrorText error={terms.error} /> : (
        <div data-tour="donem-tablo" className="overflow-x-auto">
          <table className="table">
            <thead>
              <tr>
                <th>Bölüm</th>
                <th>Durum</th>
                <th>Ders sayısı</th>
                <th>Kapatılma / arşivlenme</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.departmentId} aria-selected={selected.has(r.departmentId)}
                  onClick={() => toggle(r.departmentId, !selected.has(r.departmentId))}
                  className={`cursor-pointer select-none transition-colors ${selected.has(r.departmentId) ? "bg-orange-50 shadow-[inset_3px_0_0_#f97316] hover:bg-orange-100" : "hover:bg-stone-50"}`}>
                  <td>
                    <span className={`font-medium ${selected.has(r.departmentId) ? "text-orange-800" : "text-stone-900"}`}>{r.departmentName}</span>
                    <span className="ml-2 text-xs text-stone-500">{r.departmentCode}</span>
                  </td>
                  <td><span className={`badge ${badge[r.status]}`}>{termStatusLabel[r.status]}</span></td>
                  <td>{r.courseCount}</td>
                  <td className="text-xs text-stone-600">
                    {r.archivedAt ? `Arşivlendi: ${new Date(r.archivedAt).toLocaleDateString("tr-TR")}`
                      : r.closedAt ? `Kapatıldı: ${new Date(r.closedAt).toLocaleDateString("tr-TR")}` : "—"}
                  </td>
                </tr>
              ))}
              {rows.length === 0 && <tr><td colSpan={4} className="py-10 text-center text-stone-500">Fakültede tanımlı bölüm yok. soldaki “Fakülte ve bölümler” bölümünden ekleyin.</td></tr>}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}
