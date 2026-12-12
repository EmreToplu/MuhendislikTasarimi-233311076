import { useEffect, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../api/client";
import type { Assistant, AssistantCandidate } from "../api/rolesTypes";
import { errorText, useConfirm, useToast } from "./feedback";
import { ErrorText, Modal, Spinner } from "./ui";

/**
 * [ROLLER] Dersin yardımcı öğretim elemanları. canManage (sorumlu öğretim elemanı) ise yardımcı ekleyip kaldırabilir;
 * değilse liste salt okunurdur.
 */
export function AssistantsModal({ courseId, open, onClose, canManage = false }:
  { courseId: number; open: boolean; onClose: () => void; canManage?: boolean }) {
  const qc = useQueryClient();
  const toast = useToast();
  const confirm = useConfirm();
  const [search, setSearch] = useState("");
  const [debounced, setDebounced] = useState("");

  useEffect(() => {
    const t = setTimeout(() => setDebounced(search.trim()), 300);
    return () => clearTimeout(t);
  }, [search]);

  const list = useQuery({
    queryKey: ["assistants", courseId],
    enabled: open,
    queryFn: () => api.get<Assistant[]>(`/courses/${courseId}/assistants`),
  });
  const candidates = useQuery({
    queryKey: ["assistants", courseId, "candidates", debounced],
    enabled: open && canManage,
    queryFn: () => api.get<AssistantCandidate[]>(`/courses/${courseId}/assistants/candidates?q=${encodeURIComponent(debounced)}`),
  });

  const add = useMutation({
    mutationFn: (c: AssistantCandidate) => api.post(`/courses/${courseId}/assistants`, { userId: c.userId }),
    onSuccess: (_d, c) => {
      toast.success(`${c.displayName} yardımcı olarak eklendi.`);
      setSearch("");
      qc.invalidateQueries({ queryKey: ["assistants", courseId] });
    },
    onError: (e) => toast.error(errorText(e)),
  });
  const remove = useMutation({
    mutationFn: (a: Assistant) => api.del(`/courses/${courseId}/assistants/${a.userId}`),
    onSuccess: (_d, a) => {
      toast.success(`${a.displayName} yardımcılıktan çıkarıldı.`);
      qc.invalidateQueries({ queryKey: ["assistants", courseId] });
    },
    onError: (e) => toast.error(errorText(e)),
  });

  const ask = async (a: Assistant) => {
    if (await confirm({ title: "Yardımcı çıkarılsın mı?", message: `${a.displayName} bu dersten yardımcı olarak çıkarılsın mı?`, confirmText: "Kaldır", tone: "danger" }))
      remove.mutate(a);
  };

  return (
    <Modal open={open} title="Yardımcılar" onClose={onClose}
      footer={<button className="btn-outline" onClick={onClose}>Kapat</button>}>
      <div className="space-y-4">
        <p className="text-sm text-stone-600">
          {canManage ? "Yardımcı, bu derste sınav ve rapor işlemlerini sizinle birlikte yapar." : "Yardımcıları bölüm başkanı atar."}
        </p>
        {list.isLoading ? <Spinner /> : (
          <div className="rounded-lg border border-stone-200">
            {list.data?.map((a) => (
              <div key={a.userId} className="flex items-center gap-3 border-b border-stone-100 px-3 py-2 text-sm last:border-0">
                <div className="flex-1">
                  <div className="font-medium">{a.displayName}</div>
                  <div className="text-xs text-stone-500">{a.email}{a.departmentName ? ` · ${a.departmentName}` : ""}</div>
                </div>
                <span className="text-xs text-stone-400">{new Date(a.assignedAt).toLocaleDateString("tr-TR")}</span>
                {canManage && (
                  <button className="btn-secondary" disabled={remove.isPending} onClick={() => ask(a)}>Kaldır</button>
                )}
              </div>
            ))}
            {list.data?.length === 0 && <p className="p-3 text-sm text-stone-500">Bu derse henüz yardımcı atanmadı.</p>}
          </div>
        )}
        <ErrorText error={list.error} />

        {canManage && (
          <div className="space-y-2">
            <label className="text-sm font-medium text-stone-700">Yardımcı ekle</label>
            <input className="input" placeholder="Ad, e-posta veya personel no ile ara" value={search} onChange={(e) => setSearch(e.target.value)} />
            {candidates.isLoading ? <Spinner /> : (
              <div className="max-h-56 overflow-auto rounded-lg border border-stone-200">
                {candidates.data?.map((c) => (
                  <div key={c.userId} className="flex items-center gap-3 border-b border-stone-100 px-3 py-2 text-sm last:border-0">
                    <div className="flex-1">
                      <div className="font-medium">{c.displayName}</div>
                      <div className="text-xs text-stone-500">{c.email}{c.departmentName ? ` · ${c.departmentName}` : ""}</div>
                    </div>
                    <button className="btn-primary" disabled={add.isPending} onClick={() => add.mutate(c)}>Ekle</button>
                  </div>
                ))}
                {candidates.data?.length === 0 && (
                  <p className="p-3 text-sm text-stone-500">
                    {debounced ? "Aramanıza uyan hesap bulunamadı." : "Bölümünüzde atanabilecek yardımcı öğretim elemanı hesabı yok. Hesabı bölüm başkanı açar."}
                  </p>
                )}
              </div>
            )}
            <ErrorText error={candidates.error} />
          </div>
        )}
      </div>
    </Modal>
  );
}
