// [YONETIM] Sistem yöneticisinin yayımladığı duyuru ve bakım uyarısı (herkese açık /api/system/status).
import { useQuery } from "@tanstack/react-query";
import { api } from "../api/client";

export interface SystemStatus { maintenance: boolean; maintenanceMessage: string | null; announcement: string | null; passwordMinLength: number; tempPasswordHours: number }

export function useSystemStatus() {
  return useQuery({
    queryKey: ["system-status"],
    queryFn: () => api.get<SystemStatus>("/system/status"),
    refetchInterval: 60_000,
    staleTime: 30_000,
    retry: false,
  });
}

export default function SystemBanner() {
  const s = useSystemStatus();
  if (!s.data) return null;
  return (
    <>
      {s.data.maintenance && (
        <div role="alert" className="no-print border-b border-red-200 bg-red-50 px-4 py-2 text-center text-sm text-red-800">
          {s.data.maintenanceMessage || "Sistem bakımda. Kısa süre sonra yeniden deneyin."}
        </div>
      )}
      {s.data.announcement && (
        <div className="no-print border-b border-orange-200 bg-orange-50 px-4 py-2 text-center text-sm text-orange-800">
          {s.data.announcement}
        </div>
      )}
    </>
  );
}
