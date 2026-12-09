import { useQuery } from "@tanstack/react-query";
import { api } from "../api/client";
import type { Assistant } from "../api/rolesTypes";
import { ErrorText, Modal, Spinner } from "./ui";

/**
 * [ROLLER] Dersin yardımcı öğretim elemanları (salt okunur). Yardımcıyı bölüm başkanı atar (Bölüm Yönetimi > Dersler);
 * sorumlu öğretim elemanı burada yalnızca atanmış yardımcıları görür.
 */
export function AssistantsModal({ courseId, open, onClose }: { courseId: number; open: boolean; onClose: () => void }) {
  const list = useQuery({
    queryKey: ["assistants", courseId],
    enabled: open,
    queryFn: () => api.get<Assistant[]>(`/courses/${courseId}/assistants`),
  });

  return (
    <Modal open={open} title="Yardımcılar" onClose={onClose}
      footer={<button className="btn-outline" onClick={onClose}>Kapat</button>}>
      <div className="space-y-4">
        <p className="text-sm text-stone-600">Yardımcı, bu derste sınav ve rapor işlemlerini sizinle birlikte yapar. Yardımcıları bölüm başkanı atar.</p>
        {list.isLoading ? <Spinner /> : (
          <div className="rounded-lg border border-stone-200">
            {list.data?.map((a) => (
              <div key={a.userId} className="flex items-center gap-3 border-b border-stone-100 px-3 py-2 text-sm last:border-0">
                <div className="flex-1">
                  <div className="font-medium">{a.displayName}</div>
                  <div className="text-xs text-stone-500">{a.email}{a.departmentName ? ` · ${a.departmentName}` : ""}</div>
                </div>
                <span className="text-xs text-stone-400">{new Date(a.assignedAt).toLocaleDateString("tr-TR")}</span>
              </div>
            ))}
            {list.data?.length === 0 && <p className="p-3 text-sm text-stone-500">Bu derse henüz yardımcı atanmadı.</p>}
          </div>
        )}
        <ErrorText error={list.error} />
      </div>
    </Modal>
  );
}
