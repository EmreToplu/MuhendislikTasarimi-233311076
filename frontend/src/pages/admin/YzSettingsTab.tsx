// [YZ] Yapay zekâ ayarları: çıktı eşiği, YZ açma/kapama, istek günlüğü.
import { useEffect, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { AiLogRow, AiModelRow, AiModels, YzSettings } from "../../api/yzTypes";
import { Alert, ErrorText, Modal, Spinner } from "../../components/ui";
import { errorText, useConfirm, useToast } from "../../components/feedback";

interface AiKey { id: number; label: string; hint: string; createdAt: string; active: boolean }

/**
 * [YZ] Gemini API anahtarları. Anahtar eklenir ve gösterilmez (yalnızca son 4 karakter). En son eklenen anahtar kullanılır;
 * bir anahtar silinip yenisi eklendiğinde sistem hemen yeni anahtar üzerinden çalışır.
 */
function AiKeysCard() {
  const qc = useQueryClient();
  const toast = useToast();
  const confirm = useConfirm();
  const keys = useQuery({ queryKey: ["ai-keys"], queryFn: () => api.get<AiKey[]>("/admin/ai-keys") });
  const [adding, setAdding] = useState(false);
  const [label, setLabel] = useState("");
  const [key, setKey] = useState("");

  const refresh = () => {
    qc.invalidateQueries({ queryKey: ["ai-keys"] });
    qc.invalidateQueries({ queryKey: ["yz-settings"] });
    qc.invalidateQueries({ queryKey: ["ai-status"] });
  };

  const add = useMutation({
    mutationFn: () => api.post<AiKey>("/admin/ai-keys", { label, key }),
    onSuccess: () => { toast.success("API anahtarı eklendi. Sistem bundan sonra bu anahtarı kullanır."); setAdding(false); setLabel(""); setKey(""); refresh(); },
    onError: (e) => toast.error(errorText(e)),
  });

  const remove = async (k: AiKey) => {
    const ok = await confirm({
      title: "API anahtarı silinsin mi?",
      message: `${k.label} (…${k.hint}) silinecek. ${k.active ? "Bu anahtar şu an kullanımda; silinince yalnızca yeni bir anahtar eklenene ya da .env anahtarı varsa yapay zekâ çalışır." : ""}`,
      confirmText: "Sil", tone: "danger",
    });
    if (!ok) return;
    try {
      await api.del(`/admin/ai-keys/${k.id}`);
      toast.success("Anahtar silindi.");
      refresh();
    } catch (e) { toast.error(errorText(e)); }
  };

  return (
    <div data-tour="yz-anahtar" className="card space-y-4 p-5">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h2 className="text-lg font-semibold">Gemini API anahtarları</h2>
          <p className="mt-1 text-sm text-stone-600">Yapay zekâ özellikleri bu anahtarlarla çalışır. Anahtarlar şifreli saklanır, ekranda yalnızca son 4 karakter görünür.</p>
        </div>
        <button className="btn-gold" onClick={() => setAdding(true)}>+ Anahtar ekle</button>
      </div>

      {keys.isLoading ? <Spinner /> : keys.error ? <ErrorText error={keys.error} /> : (
        <div className="overflow-x-auto">
          <table className="table">
            <thead><tr><th>Ad</th><th>Anahtar</th><th>Eklenme</th><th>Durum</th><th className="text-right">İşlem</th></tr></thead>
            <tbody>
              {(keys.data ?? []).map((k) => (
                <tr key={k.id}>
                  <td>{k.label}</td>
                  <td className="font-mono text-xs">…{k.hint}</td>
                  <td className="text-xs text-stone-600">{new Date(k.createdAt).toLocaleDateString("tr-TR")}</td>
                  <td>{k.active ? <span className="badge bg-emerald-100 text-emerald-800">Kullanımda</span> : <span className="badge bg-stone-200 text-stone-700">Yedek</span>}</td>
                  <td className="text-right"><button className="btn-outline btn-sm" onClick={() => remove(k)}>Sil</button></td>
                </tr>
              ))}
              {(keys.data ?? []).length === 0 && <tr><td colSpan={5} className="py-6 text-center text-stone-500">Kayıtlı anahtar yok. Eklenmezse yalnızca proje klasöründeki .env anahtarı kullanılır.</td></tr>}
            </tbody>
          </table>
        </div>
      )}

      <Modal open={adding} title="Gemini API anahtarı ekle" onClose={() => setAdding(false)}
        footer={<>
          <button className="btn-outline" onClick={() => setAdding(false)}>Vazgeç</button>
          <button className="btn-primary" disabled={key.trim().length < 20 || add.isPending} onClick={() => add.mutate()}>Ekle</button>
        </>}>
        <div className="space-y-3">
          <div>
            <label className="label">Ad (isteğe bağlı)</label>
            <input className="input" value={label} onChange={(e) => setLabel(e.target.value)} placeholder="Örn. Bölüm hesabı 2026" />
          </div>
          <div>
            <label className="label">API anahtarı</label>
            <input className="input font-mono" type="password" autoComplete="off" value={key} onChange={(e) => setKey(e.target.value)} />
          </div>
          <p className="text-xs text-stone-500">Anahtar eklendikten sonra tekrar görüntülenmez. Mevcut anahtarı silip yenisini eklediğinizde sistem yeni anahtarla çalışır.</p>
          <ErrorText error={add.error} />
        </div>
      </Modal>
    </div>
  );
}

/**
 * [YZ] Model sırası: tüm yapay zekâ işlemleri önce ilk açık modeli dener, hata olursa sıradakine geçer.
 * Sıra ve bekleme süresi burada ayarlanır; kodda ya da .env dosyasında tutulmaz.
 */
function ModelOrderCard() {
  const qc = useQueryClient();
  const toast = useToast();
  const q = useQuery({ queryKey: ["ai-models"], queryFn: () => api.get<AiModels>("/admin/ai-models") });
  const [rows, setRows] = useState<AiModelRow[]>([]);
  const [delay, setDelay] = useState("8");
  const [adding, setAdding] = useState("");

  useEffect(() => {
    if (q.data) { setRows(q.data.order); setDelay(String(q.data.retryDelaySeconds)); }
  }, [q.data]);

  const noteOf = (id: string) => q.data?.catalog.find((c) => c.id === id)?.note ?? "";
  const d = Number(delay);
  const delayOk = delay.trim() !== "" && Number.isInteger(d) && d >= 0 && d <= 60;
  const anyOn = rows.some((r) => r.enabled);
  const changed = !!q.data && (q.data.isDefault || d !== q.data.retryDelaySeconds
    || rows.length !== q.data.order.length
    || rows.some((r, i) => r.model !== q.data!.order[i].model || r.enabled !== q.data!.order[i].enabled));
  const available = (q.data?.catalog ?? []).filter((c) => !rows.some((r) => r.model === c.id));

  const move = (i: number, by: number) => {
    const j = i + by;
    if (j < 0 || j >= rows.length) return;
    const next = [...rows];
    [next[i], next[j]] = [next[j], next[i]];
    setRows(next);
  };

  const save = useMutation({
    mutationFn: () => api.put<AiModels>("/admin/ai-models", { order: rows.map((r) => ({ model: r.model, enabled: r.enabled })), retryDelaySeconds: d }),
    onSuccess: (res) => {
      toast.success("Model sırası kaydedildi.");
      qc.setQueryData(["ai-models"], res);
      qc.invalidateQueries({ queryKey: ["yz-settings"] });
    },
    onError: (e) => toast.error(errorText(e)),
  });

  return (
    <div data-tour="yz-model" className="card space-y-4 p-5">
      <div>
        <h2 className="text-lg font-semibold">Model sırası</h2>
        <p className="mt-1 text-sm text-stone-600">Yapay zekâ işlemleri önce ilk modeli dener; hata alırsa kısa bir beklemeden sonra bir kez daha dener, yine olmazsa sıradaki modele geçer.</p>
      </div>
      {q.isLoading ? <Spinner /> : q.error ? <ErrorText error={q.error} /> : (
        <>
          {q.data!.isDefault && <Alert kind="info">Varsayılan sıra kullanılıyor; kaydedince bu sıra geçerli olur.</Alert>}
          {!anyOn && <Alert kind="warning">En az bir model açık olmalı.</Alert>}
          <ol className="divide-y divide-stone-100 rounded-lg border border-stone-200">
            {rows.map((r, i) => (
              <li key={r.model} className={`flex items-center gap-3 px-3 py-2 ${r.enabled ? "" : "opacity-50"}`}>
                <span className="w-6 text-center text-sm font-semibold text-stone-500">{i + 1}</span>
                <div className="min-w-0 flex-1">
                  <div className="text-sm font-medium">{r.name}</div>
                  <div className="truncate text-xs text-stone-500">{noteOf(r.model)}</div>
                </div>
                <button type="button" role="switch" aria-checked={r.enabled}
                  aria-label={`${r.name} ${r.enabled ? "açık" : "kapalı"}`}
                  className={`btn-sm rounded-full border px-3 text-xs font-medium ${r.enabled ? "border-emerald-300 bg-emerald-50 text-emerald-800" : "border-stone-300 bg-stone-100 text-stone-600"}`}
                  onClick={() => setRows(rows.map((x, k) => (k === i ? { ...x, enabled: !x.enabled } : x)))}>
                  {r.enabled ? "Açık" : "Kapalı"}
                </button>
                <button type="button" className="btn-outline btn-sm" disabled={i === 0} aria-label="Yukarı taşı" onClick={() => move(i, -1)}>↑</button>
                <button type="button" className="btn-outline btn-sm" disabled={i === rows.length - 1} aria-label="Aşağı taşı" onClick={() => move(i, 1)}>↓</button>
                <button type="button" className="btn-outline btn-sm" aria-label="Kaldır" onClick={() => setRows(rows.filter((_, k) => k !== i))}>Kaldır</button>
              </li>
            ))}
            {rows.length === 0 && <li className="px-3 py-4 text-center text-sm text-stone-500">Listede model yok.</li>}
          </ol>
          <div className="flex flex-wrap items-end gap-4">
            <div>
              <label className="label">Model ekle</label>
              <select className="input" value={adding} disabled={available.length === 0}
                onChange={(e) => {
                  const c = available.find((x) => x.id === e.target.value);
                  if (c) setRows([...rows, { model: c.id, name: c.name, enabled: true }]);
                  setAdding("");
                }}>
                <option value="">{available.length === 0 ? "Eklenecek model kalmadı" : "Model seçin…"}</option>
                {available.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
              </select>
            </div>
            <div>
              <label className="label">Hata sonrası bekleme</label>
              <div className="flex items-center gap-2">
                <input className="input w-20" inputMode="numeric" value={delay} onChange={(e) => setDelay(e.target.value)} />
                <span className="text-sm text-stone-600">sn</span>
              </div>
            </div>
            <button className="btn-primary" disabled={!changed || !anyOn || !delayOk || save.isPending} onClick={() => save.mutate()}>Kaydet</button>
          </div>
          {!delayOk && <p className="text-xs text-red-700">Bekleme 0 ile 60 saniye arasında olmalı.</p>}
        </>
      )}
    </div>
  );
}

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
      <AiKeysCard />
      <ModelOrderCard />
      <div data-tour="yz-ayar" className="card space-y-4 p-5">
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
        <p className="text-xs text-stone-500">Ders bazlı eşik çıktılar penceresinden verilebilir.</p>
        <ErrorText error={save.error} />
        {saved && <Alert kind="success">Kaydedildi.</Alert>}
        <button className="btn-primary" disabled={!valid || save.isPending} onClick={() => save.mutate()}>Kaydet</button>
      </div>

      <div data-tour="yz-gunluk" className="card overflow-x-auto p-5">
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
