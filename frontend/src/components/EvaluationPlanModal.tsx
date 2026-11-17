// [SINAV] Ders değerlendirme planı: bileşen ağırlıkları (toplam 100) ve derse özel bütünleme kuralı.
import { useEffect, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../api/client";
import type { EvaluationPlan } from "../api/sinavTypes";
import type { MakeupRule } from "../api/types";
import { Alert, ErrorText, Modal, Spinner } from "./ui";
import { useToast } from "./feedback";
import { fmt, parseNum } from "../lib/labels";

const PRESETS: { label: string; weights: Record<string, number> }[] = [
  { label: "Vize %40 + Final %60", weights: { Vize: 40, Final: 60 } },
  { label: "Tek final %100", weights: { Final: 100 } },
  { label: "Proje %50 + Final %50", weights: { Proje: 50, Final: 50 } },
  { label: "Vize %30 + Kısa sınav %10 + Final %60", weights: { Vize: 30, KisaSinav: 10, Final: 60 } },
];

export function EvaluationPlanModal({ courseId, open, onClose }: { courseId: number; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const plan = useQuery({
    queryKey: ["evaluation-plan", courseId],
    queryFn: () => api.get<EvaluationPlan>(`/courses/${courseId}/evaluation-plan`),
    enabled: open,
    staleTime: 0,
  });
  const [w, setW] = useState<Record<string, string>>({});
  const [rule, setRule] = useState<MakeupRule | "">("");

  useEffect(() => {
    if (!plan.data) return;
    setW(Object.fromEntries(Object.entries(plan.data.weights).map(([k, v]) => [k, String(v)])));
    setRule(plan.data.makeupRule ?? "");
  }, [plan.data]);

  const sum = Object.values(w).reduce((s, x) => s + (parseNum(x) ?? 0), 0);
  const sumOk = Math.abs(sum - 100) < 0.001;

  const done = async () => {
    await qc.invalidateQueries({ queryKey: ["evaluation-plan", courseId] });
    await qc.invalidateQueries({ queryKey: ["course"] });
    await qc.invalidateQueries({ queryKey: ["term"] });
  };
  const save = useMutation({
    mutationFn: () => api.put(`/courses/${courseId}/evaluation-plan`, {
      weights: Object.fromEntries(Object.entries(w).map(([k, v]) => [k, parseNum(v) ?? 0]).filter(([, v]) => (v as number) > 0)),
      makeupRule: rule === "" ? null : rule,
    }),
    onSuccess: async () => { await done(); toast.success("Değerlendirme planı kaydedildi."); onClose(); },
  });
  const reset = useMutation({
    mutationFn: () => api.del(`/courses/${courseId}/evaluation-plan`),
    onSuccess: async () => { await done(); toast.info("Ders planı kaldırıldı; sistem varsayılanı kullanılacak."); onClose(); },
  });

  const d = plan.data;
  const ruleName = (r: MakeupRule) => (r === "MakeupReplacesFinal" ? "bütünleme esas alınır" : "yüksek olan alınır");

  return (
    <Modal open={open} wide title="Değerlendirme planı" onClose={onClose}
      footer={
        <>
          {d && !d.isDefault && (
            <button className="btn-danger mr-auto" disabled={reset.isPending} onClick={() => reset.mutate()}>Sistem varsayılanına dön</button>
          )}
          <button className="btn-outline" onClick={onClose}>Vazgeç</button>
          <button className="btn-primary" disabled={!sumOk || save.isPending} onClick={() => save.mutate()}>Kaydet</button>
        </>
      }>
      {plan.isLoading && <Spinner />}
      <ErrorText error={plan.error} />
      {d && (
        <div className="space-y-5">
          <p className="text-sm text-stone-600">
            Dönem notu, bileşenlerin ağırlıklı toplamıdır. Aynı türden birden fazla bileşen (Kısa Sınav 1, 2, 3…) o grubun ağırlığında ortalanır.
            Ağırlıkların toplamı 100 olmalıdır. {d.isDefault && <b>Şu an sistem varsayılanı gösteriliyor.</b>}
          </p>
          {d.finalized && (
            <Alert kind="warning">
              Bu dersin dönem notları kesinleştirilmiş. Plan değişikliği kesinleşmiş sonuçları etkilemez; yeni plana göre sonuç için dönem sayfasından gerekçeyle yeniden kesinleştirin.
            </Alert>
          )}

          <div className="flex flex-wrap gap-2">
            {PRESETS.map((p) => (
              <button key={p.label} type="button" className="btn-outline btn-sm"
                onClick={() => setW(Object.fromEntries(Object.entries(p.weights).map(([k, v]) => [k, String(v)])))}>{p.label}</button>
            ))}
          </div>

          <div className="grid gap-3 sm:grid-cols-2">
            {d.options.map((o) => {
              const on = (parseNum(w[o.key] ?? "") ?? 0) > 0;
              return (
                <div key={o.key} className={`flex items-center gap-3 rounded-xl border px-3 py-2.5 ${on ? "border-orange-300 bg-orange-50/50" : "border-stone-200"}`}>
                  <div className="min-w-0 flex-1">
                    <div className="font-medium text-stone-900">{o.label}</div>
                    <div className="text-xs text-stone-500">{o.examCount > 0 ? `${o.examCount} sınav girişi` : "henüz giriş yok"}</div>
                  </div>
                  <div className="relative">
                    <input className="input w-24 pr-7 text-center" inputMode="decimal" value={w[o.key] ?? ""} placeholder="0"
                      aria-label={`${o.label} ağırlığı`} onChange={(e) => setW((x) => ({ ...x, [o.key]: e.target.value }))} />
                    <span className="pointer-events-none absolute right-3 top-1/2 -translate-y-1/2 text-xs text-stone-400">%</span>
                  </div>
                </div>
              );
            })}
          </div>
          <p className={`text-sm ${sumOk ? "text-emerald-700" : "text-red-600"}`}>
            Toplam: %{fmt(sum)} {sumOk ? "✓" : "— toplam 100 olmalıdır"}
          </p>

          <div>
            <label className="label">Bütünleme kuralı</label>
            <select className="input max-w-md" value={rule} onChange={(e) => setRule(e.target.value as MakeupRule | "")}>
              <option value="">Sistem kuralı ({ruleName(d.defaultMakeupRule)})</option>
              <option value="MakeupReplacesFinal">Bu ders için: bütünleme esas alınır</option>
              <option value="HigherOfBoth">Bu ders için: final ve bütünlemeden yüksek olan alınır</option>
            </select>
            <p className="mt-1 text-xs text-stone-500">Bütünleme finalin yerine geçer ve finalle aynı ağırlığı taşır; derse özel kural sistem kuralını ezer.</p>
          </div>
          <ErrorText error={save.error || reset.error} />
        </div>
      )}
    </Modal>
  );
}
