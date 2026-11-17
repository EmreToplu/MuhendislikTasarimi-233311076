import { useEffect, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../api/client";
import type { Assistant, AssistantCandidate } from "../api/rolesTypes";
import { ErrorText, Modal, Spinner } from "./ui";
import { errorText, useConfirm, useToast } from "./feedback";

/**
 * [ROLLER] Yardımcı öğretim elemanları (yalnızca dersin sorumlusuna görünür). Kullanıcı listesinden arayıp atar,
 * yetkisini kaldırır. Yardımcı sınav, puanlama, eşleştirme ve rapor işlemlerini yapar; başka yardımcı atayamaz,
 * ders bilgilerini değiştiremez.
 */
export function AssistantsModal({ courseId, open, onClose }: { courseId: number; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const confirm = useConfirm();
  const [q, setQ] = useState("");
  const [dq, setDq] = useState("");

  // arama kutusu için kısa gecikme
  useEffect(() => {
    const t = setTimeout(() => setDq(q.trim()), 250);
    return () => clearTimeout(t);
  }, [q]);

  const list = useQuery({
    queryKey: ["assistants", courseId],
    enabled: open,
    queryFn: () => api.get<Assistant[]>(`/courses/${courseId}/assistants`),
  });
  const cands = useQuery({
    queryKey: ["assistant-candidates", courseId, dq],
    enabled: open,
    queryFn: () => api.get<AssistantCandidate[]>(`/courses/${courseId}/assistants/candidates?q=${encodeURIComponent(dq)}`),
  });

  const refresh = () => {
    qc.invalidateQueries({ queryKey: ["assistants", courseId] });
    qc.invalidateQueries({ queryKey: ["assistant-candidates", courseId] });
  };

  const add = useMutation({
    mutationFn: (userId: number) => api.post<Assistant>(`/courses/${courseId}/assistants`, { userId }),
    onSuccess: (a) => { toast.success(`${a.displayName} yardımcı olarak atandı.`); refresh(); },
    onError: (e) => toast.error(errorText(e)),
  });
  const remove = useMutation({
    mutationFn: (userId: number) => api.del(`/courses/${courseId}/assistants/${userId}`),
    onSuccess: () => { toast.success("Yardımcının yetkisi kaldırıldı."); refresh(); },
    onError: (e) => toast.error(errorText(e)),
  });

  const askRemove = async (a: Assistant) => {
    const ok = await confirm({
      title: "Yardımcının yetkisi kaldırılsın mı?",
      message: `${a.displayName} bu derste artık sınav, puanlama ve rapor işlemi yapamayacak. Daha önce girdiği veriler korunur.`,
      confirmText: "Yetkiyi kaldır",
      tone: "danger",
    });
    if (ok) remove.mutate(a.userId);
  };

  return (
    <Modal open={open} title="Yardımcı öğretim elemanları" onClose={onClose} wide
      footer={<button className="btn-outline" onClick={onClose}>Kapat</button>}>
      <div className="space-y-5">
        <p className="text-sm text-stone-600">
          Yardımcı, bu derste sizinle aynı sınav, puanlama, eşleştirme ve raporlama işlemlerini yapar. Başka yardımcı atayamaz, ders bilgilerini değiştiremez ve
          silemez; bölüm ve fakülte ayarlarına erişemez.
        </p>

        <section>
          <h3 className="mb-2 text-sm font-semibold text-stone-800">Atanmış yardımcılar</h3>
          {list.isLoading ? <Spinner /> : (
            <div className="rounded-lg border border-stone-200">
              {list.data?.map((a) => (
                <div key={a.userId} className="flex items-center gap-3 border-b border-stone-100 px-3 py-2 text-sm last:border-0">
                  <div className="flex-1">
                    <div className="font-medium">{a.displayName}</div>
                    <div className="text-xs text-stone-500">{a.email}{a.departmentName ? ` · ${a.departmentName}` : ""}</div>
                  </div>
                  <span className="text-xs text-stone-400">{new Date(a.assignedAt).toLocaleDateString("tr-TR")}</span>
                  <button className="btn-danger btn-sm" disabled={remove.isPending} onClick={() => askRemove(a)}>Yetkiyi kaldır</button>
                </div>
              ))}
              {list.data?.length === 0 && <p className="p-3 text-sm text-stone-500">Bu derse henüz yardımcı atanmadı.</p>}
            </div>
          )}
          <ErrorText error={list.error} />
        </section>

        <section>
          <h3 className="mb-2 text-sm font-semibold text-stone-800">Yardımcı ekle</h3>
          <input className="input" placeholder="Kullanıcı listesinde ad, e-posta ya da personel numarasıyla ara…" value={q} onChange={(e) => setQ(e.target.value)} />
          <div className="mt-2 max-h-56 overflow-y-auto rounded-lg border border-stone-200">
            {cands.data?.map((c) => (
              <div key={c.userId} className="flex items-center gap-3 border-b border-stone-100 px-3 py-2 text-sm last:border-0">
                <div className="flex-1">
                  <div className="font-medium">{c.displayName}</div>
                  <div className="text-xs text-stone-500">{c.email}{c.departmentName ? ` · ${c.departmentName}` : ""}</div>
                </div>
                <button className="btn-gold btn-sm" disabled={add.isPending} onClick={() => add.mutate(c.userId)}>Yardımcı ata</button>
              </div>
            ))}
            {cands.isLoading && <p className="p-3 text-sm text-stone-500">Aranıyor…</p>}
            {cands.data?.length === 0 && <p className="p-3 text-sm text-stone-500">Uygun kullanıcı bulunamadı.</p>}
          </div>
          <ErrorText error={cands.error} />
        </section>
      </div>
    </Modal>
  );
}
