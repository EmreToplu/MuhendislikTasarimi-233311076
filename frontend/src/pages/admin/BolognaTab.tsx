// [YZ] Bologna karşılaştırma ve seçili değişiklikleri uygulama sekmesi.
import { useEffect, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { BolognaApplyResult, BolognaCompare, DiffKind } from "../../api/yzTypes";
import { Alert, ErrorText, Spinner } from "../../components/ui";

const KIND: Record<DiffKind, { text: string; cls: string }> = {
  New: { text: "Yeni", cls: "bg-emerald-100 text-emerald-800" },
  Changed: { text: "Değişen", cls: "bg-amber-100 text-amber-800" },
  Removed: { text: "Kaldırılan", cls: "bg-red-100 text-red-800" },
};
const Badge = ({ kind }: { kind: DiffKind }) => (
  <span className={`rounded-full px-2 py-0.5 text-xs font-semibold ${KIND[kind].cls}`}>{KIND[kind].text}</span>
);

export default function BolognaTab() {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ["bologna-compare"], queryFn: () => api.get<BolognaCompare>("/admin/bologna/compare") });
  const [sel, setSel] = useState<Set<string>>(new Set());
  const [result, setResult] = useState<BolognaApplyResult | null>(null);

  // Varsayılan: kaldırılanlar işaretsiz, uygulanamayanlar seçilemez
  useEffect(() => {
    if (!q.data) return;
    const s = new Set<string>();
    q.data.courses.forEach((c) => { if (c.applicable && c.kind !== "Removed") s.add(c.key); });
    q.data.outcomes.forEach((o) => { if (o.kind !== "Removed") s.add(o.key); });
    setSel(s);
  }, [q.data]);

  const toggle = (k: string) => setSel((p) => { const n = new Set(p); if (n.has(k)) n.delete(k); else n.add(k); return n; });

  const apply = useMutation({
    mutationFn: () => api.post<BolognaApplyResult>("/admin/bologna/apply", { keys: [...sel] }),
    onSuccess: async (r) => {
      setResult(r);
      await qc.invalidateQueries({ queryKey: ["bologna-compare"] });
      await qc.invalidateQueries({ queryKey: ["courses"] });
    },
  });

  if (q.isLoading) return <Spinner />;
  if (q.error) return <ErrorText error={q.error} />;
  const d = q.data!;
  const empty = d.courses.length === 0 && d.outcomes.length === 0;

  return (
    <div className="space-y-6">
      <div className="card p-5">
        <h2 className="text-lg font-semibold">Bologna Karşılaştırması</h2>
        <p className="mt-1 text-sm text-stone-500">
          Kaynak: {d.sourceName} · {d.sourceCourseCount} ders, {d.sourceOutcomeCount} öğrenme çıktısı. Değişen bir çıktı yerinde güncellenmez; eski sürüm pasifleşir, yeni sürüm eklenir.
        </p>
        {/* TODO-ROL: DepartmentHead (kendi bölümü) */}
      </div>
      {result && (
        <Alert kind="success">
          {result.appliedCourses} ders, {result.appliedOutcomes} çıktı uygulandı{result.skipped > 0 ? `, ${result.skipped} atlandı` : ""}.
          {result.messages.length > 0 && <ul className="mt-1 list-disc pl-5">{result.messages.map((m) => <li key={m}>{m}</li>)}</ul>}
        </Alert>
      )}
      {empty && <Alert kind="info">Kaynakla sistem arasında fark yok.</Alert>}

      {d.courses.length > 0 && (
        <div className="card overflow-x-auto p-5">
          <h3 className="mb-3 font-semibold">Dersler</h3>
          <table className="w-full text-sm">
            <thead><tr className="text-left text-stone-500"><th className="w-8" /><th>Ders</th><th>Durum</th><th>Alan değişiklikleri (eski → yeni)</th></tr></thead>
            <tbody>
              {d.courses.map((c) => (
                <tr key={c.key} className="border-t border-stone-100 align-top">
                  <td className="py-2"><input type="checkbox" className="accent-orange-500" disabled={!c.applicable} checked={sel.has(c.key)} onChange={() => toggle(c.key)} /></td>
                  <td className="py-2 font-medium">{c.courseCode}</td>
                  <td className="py-2"><Badge kind={c.kind} /></td>
                  <td className="py-2">
                    {c.note && <div className="text-xs text-stone-500">{c.note}</div>}
                    {c.fields.map((f) => (
                      <div key={f.field}><span className="text-stone-500">{f.field}:</span> <span className="text-red-700 line-through">{f.old ?? "—"}</span> → <span className="text-emerald-700">{f.new ?? "—"}</span></div>
                    ))}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {d.outcomes.length > 0 && (
        <div className="card overflow-x-auto p-5">
          <h3 className="mb-3 font-semibold">Öğrenme çıktıları</h3>
          <table className="w-full text-sm">
            <thead><tr className="text-left text-stone-500"><th className="w-8" /><th>Ders</th><th>Çıktı</th><th>Durum</th><th>Eski → Yeni açıklama</th></tr></thead>
            <tbody>
              {d.outcomes.map((o) => (
                <tr key={o.key} className="border-t border-stone-100 align-top">
                  <td className="py-2"><input type="checkbox" className="accent-orange-500" checked={sel.has(o.key)} onChange={() => toggle(o.key)} /></td>
                  <td className="py-2">{o.courseCode}</td>
                  <td className="py-2 font-medium">{o.outcomeCode}{o.existingVersion ? <span className="ml-1 text-xs text-stone-400">v{o.existingVersion}</span> : null}</td>
                  <td className="py-2">
                    <Badge kind={o.kind} />
                    {o.kind === "Changed" && o.usedInExams && <div className="mt-1 text-xs text-amber-700">Sınavlarda kullanıldı</div>}
                  </td>
                  <td className="py-2">
                    {o.oldDescription && <div className="text-red-700 line-through">{o.oldDescription}</div>}
                    {o.newDescription && <div className="text-emerald-700">{o.newDescription}</div>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <ErrorText error={apply.error} />
      <button className="btn-primary" disabled={sel.size === 0 || apply.isPending} onClick={() => apply.mutate()}>
        {apply.isPending ? "Uygulanıyor…" : `Seçilenleri uygula (${sel.size})`}
      </button>
    </div>
  );
}
