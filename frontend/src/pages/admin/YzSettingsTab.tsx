// [YZ] Yapay zekâ ayarları: çıktı eşiği, YZ açma/kapama, istek günlüğü.
import { useEffect, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { AiLogRow, YzSettings } from "../../api/yzTypes";
import { Alert, ErrorText, Spinner } from "../../components/ui";

export default function YzSettingsTab() {
  const qc = useQueryClient();
  const s = useQuery({ queryKey: ["yz-settings"], queryFn: () => api.get<YzSettings>("/admin/yz-settings") });
  const log = useQuery({ queryKey: ["ai-log"], queryFn: () => api.get<AiLogRow[]>("/admin/ai-log") });
  const [threshold, setThreshold] = useState("60");
  const [enabled, setEnabled] = useState(true);
  const [saved, setSaved] = useState(false);

  useEffect(() => { if (s.data) { setThreshold(String(s.data.outcomeThreshold)); setEnabled(s.data.aiEnabled); } }, [s.data]);

  const save = useMutation({
    mutationFn: () => api.put("/admin/yz-settings", { outcomeThreshold: Number(threshold.replace(",", ".")), aiEnabled: enabled }),
    onSuccess: async () => {
      setSaved(true);
      await qc.invalidateQueries({ queryKey: ["yz-settings"] });
      await qc.invalidateQueries({ queryKey: ["ai-status"] });
    },
  });

  if (s.isLoading) return <Spinner />;
  if (s.error) return <ErrorText error={s.error} />;
  const t = Number(threshold.replace(",", "."));
  const valid = Number.isFinite(t) && t >= 0 && t <= 100;

  return (
    <div className="space-y-6">
      <div className="card space-y-4 p-5">
        <h2 className="text-lg font-semibold">Yapay Zekâ ve Çıktı Ayarları</h2>
        {!s.data!.geminiConfigured && <Alert kind="warning">Gemini anahtarı yapılandırılmamış.</Alert>}
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" className="accent-orange-500" checked={enabled} onChange={(e) => { setEnabled(e.target.checked); setSaved(false); }} />
          Yapay zekâ özellikleri açık
        </label>
        <p className="text-xs text-stone-500">Kapalıyken YZ uç noktaları 409 AI_DISABLED döner; düğmeler gizlenir veya açıklanır. Notlar hiçbir koşulda YZ tarafından değiştirilmez.</p>
        <div className="w-48">
          <label className="label">Öğrenme çıktısı başarı eşiği (%)</label>
          <input className="input" inputMode="decimal" value={threshold} onChange={(e) => { setThreshold(e.target.value); setSaved(false); }} />
        </div>
        <p className="text-xs text-stone-500">Model: {s.data!.model} (yedekler: {s.data!.fallbackModels || "—"}). Ders bazlı eşik çıktılar penceresinden verilebilir.</p>
        <ErrorText error={save.error} />
        {saved && <Alert kind="success">Kaydedildi.</Alert>}
        <button className="btn-primary" disabled={!valid || save.isPending} onClick={() => save.mutate()}>Kaydet</button>
      </div>

      <div className="card overflow-x-auto p-5">
        <h3 className="mb-3 font-semibold">YZ istek günlüğü</h3>
        {log.isLoading ? <Spinner /> : (
          <table className="w-full text-sm">
            <thead><tr className="text-left text-stone-500"><th>Zaman</th><th>Özellik</th><th>Model</th><th>İstek</th><th>Yanıt</th><th>Sonuç</th></tr></thead>
            <tbody>
              {(log.data ?? []).map((r) => (
                <tr key={r.id} className="border-t border-stone-100">
                  <td className="py-1.5">{new Date(r.at).toLocaleString("tr-TR")}</td>
                  <td>{r.feature}</td>
                  <td>{r.modelVersion ?? r.model}</td>
                  <td>{r.promptChars}</td>
                  <td>{r.responseChars}</td>
                  <td className={r.success ? "text-emerald-700" : "text-red-700"}>{r.success ? "Başarılı" : r.errorCode ?? "Hata"}</td>
                </tr>
              ))}
              {(log.data ?? []).length === 0 && <tr><td colSpan={6} className="py-3 text-stone-400">Kayıt yok.</td></tr>}
            </tbody>
          </table>
        )}
      </div>
    </div>
  );
}
