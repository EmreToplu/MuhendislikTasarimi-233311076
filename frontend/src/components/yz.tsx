// [YZ] Yapay zekâ ortak bileşenleri: uyarı notu, açık/kapalı durumu.
import { useQuery } from "@tanstack/react-query";
import { api } from "../api/client";
import type { AiStatus } from "../api/yzTypes";

export const AI_DISCLAIMER = "Yapay zekâ önerisidir, hata yapabilir; son karar öğretim elemanınındır.";

/** Her YZ çıktısının yanında gösterilen not. */
export function AiDisclaimer({ className = "" }: { className?: string }) {
  return <p className={`text-[11px] italic text-stone-500 ${className}`}>{AI_DISCLAIMER}</p>;
}

/** Yönetici YZ'yi kapattıysa false (düğmeler gizlenir / açıklamalı pasif olur). */
export function useAiStatus() {
  const q = useQuery({ queryKey: ["ai-status"], queryFn: () => api.get<AiStatus>("/ai/status"), staleTime: 30_000 });
  return { enabled: q.data?.enabled ?? true, configured: q.data?.configured ?? true, loading: q.isLoading };
}

export const AI_DISABLED_TEXT = "Yapay zekâ özellikleri yönetici tarafından kapatılmış.";
