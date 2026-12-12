// [YZ] Öğrenme çıktısı başarı eşiği (dekanlık). [YONETIM] Yapay zekâ anahtarları, model sırası, açma/kapama ve
// istek kayıtları yönetim paneline taşındı; burada yalnızca akademik ayar olan başarı eşiği kalır.
import { useEffect, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { YzSettings } from "../../api/yzTypes";
import { Alert, ErrorText, Spinner } from "../../components/ui";

export default function ThresholdTab() {
  const qc = useQueryClient();
  const s = useQuery({ queryKey: ["yz-settings"], queryFn: () => api.get<YzSettings>("/admin/yz-settings") });
  const [threshold, setThreshold] = useState("60");
  const [saved, setSaved] = useState(false);
  useEffect(() => { if (s.data) setThreshold(String(s.data.outcomeThreshold)); }, [s.data]);

  const save = useMutation({
    mutationFn: () => api.put("/admin/yz-settings", { outcomeThreshold: Number(threshold.replace(",", ".")), aiEnabled: s.data?.aiEnabled ?? true }),
    onSuccess: async () => { setSaved(true); await qc.invalidateQueries({ queryKey: ["yz-settings"] }); },
  });

  if (s.isLoading) return <Spinner />;
  if (s.error) return <ErrorText error={s.error} />;
  const t = Number(threshold.replace(",", "."));
  const valid = Number.isFinite(t) && t >= 0 && t <= 100;

  return (
    <div data-tour="esik-ayar" className="card max-w-xl space-y-4 p-5">
      <div>
        <h2 className="text-lg font-semibold">Öğrenme çıktısı başarı eşiği</h2>
        <p className="mt-1 text-sm text-stone-600">Öğrenme çıktısına ulaşma oranı bu yüzdenin altında kalan çıktılar raporlarda "hedefe ulaşmayan" sayılır. Ders bazlı eşik, dersin Öğrenim çıktıları penceresinden verilebilir.</p>
      </div>
      <div className="w-48">
        <label className="label">Başarı eşiği (%)</label>
        <input className="input" inputMode="decimal" value={threshold} onChange={(e) => { setThreshold(e.target.value); setSaved(false); }} />
      </div>
      <ErrorText error={save.error} />
      {saved && <Alert kind="success">Kaydedildi.</Alert>}
      <button className="btn-primary" disabled={!valid || save.isPending} onClick={() => save.mutate()}>Kaydet</button>
    </div>
  );
}
