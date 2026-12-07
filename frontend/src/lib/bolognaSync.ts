// [ROLLER] Arka plandaki Bologna aktarımının durumu. Sunucu işi sürdürür; sayfa/sekme değişse de bu sorgu her açılışta durumu okur
// ve iş sürerken 1,5 saniyede bir yeniler.
import { useQuery } from "@tanstack/react-query";
import { api } from "../api/client";
import type { BolognaSyncStatus } from "../api/rolesTypes";

export const BOLOGNA_SYNC_KEY = ["bologna-sync-status"];

export function useBolognaSyncStatus(enabled = true) {
  return useQuery({
    queryKey: BOLOGNA_SYNC_KEY,
    queryFn: () => api.get<BolognaSyncStatus>("/department/bologna-sync/status"),
    enabled,
    refetchInterval: (q) => (q.state.data?.state === "Running" ? 1500 : false),
    refetchOnMount: "always",
  });
}
