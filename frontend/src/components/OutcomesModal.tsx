import { useEffect, useState, type ReactNode } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../api/client";
import type { Outcome } from "../api/types";
import { errorText, useConfirm, useToast } from "./feedback";
import { ErrorText, Modal, Spinner } from "./ui";

interface CourseOutcomes { courseCode: string; outcomes: Outcome[]; bolognaAvailable: number; outcomeThreshold?: number | null }

/** Ders sayfasından açılan küçük pencere: dersin öğrenim çıktılarını listeler, ekler, düzenler, siler. */
export function OutcomesModal({ courseId, open, onClose }: { courseId: number; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const toast = useToast();
  const confirm = useConfirm();
  const key = ["course-outcomes", courseId];
  const data = useQuery({
    queryKey: key,
    queryFn: () => api.get<CourseOutcomes>(`/courses/${courseId}/outcomes`),
    enabled: open,
    staleTime: 0,
  });

  const [editing, setEditing] = useState<number | null>(null);
  const [code, setCode] = useState("");
  const [desc, setDesc] = useState("");
  const [thr, setThr] = useState<string | null>(null); // [YZ] derse özel başarı eşiği (boş = sistem varsayılanı)

  useEffect(() => {
    if (!open) { setEditing(null); setCode(""); setDesc(""); setThr(null); }
  }, [open]);

  // Sınav sihirbazındaki (5. adım) çıktı listesi de tazelensin
  const refresh = () => {
    qc.invalidateQueries({ queryKey: key });
    qc.invalidateQueries({ queryKey: ["outcomes"] });
  };

  const add = useMutation({
    mutationFn: () => api.post<Outcome>(`/courses/${courseId}/outcomes`, { code: code.trim(), description: desc.trim() }),
    onSuccess: (o) => {
      setCode("");
      setDesc("");
      refresh();
      toast.success(`${o.code} eklendi.`);
    },
    onError: (e) => toast.error(errorText(e)),
  });
  const update = useMutation({
    mutationFn: (o: Outcome) => api.put<Outcome>(`/courses/${courseId}/outcomes/${o.id}`, { code: o.code.trim(), description: o.description.trim() }),
    onSuccess: () => { setEditing(null); refresh(); },
    onError: (e) => toast.error(errorText(e)),
  });
  const remove = useMutation({
    mutationFn: (id: number) => api.del(`/courses/${courseId}/outcomes/${id}`),
    onSuccess: refresh,
    onError: (e) => toast.error(errorText(e)),
  });
  const saveThr = useMutation({
    mutationFn: () => {
      const t = (thr ?? "").trim() === "" ? null : Number((thr ?? "").replace(",", "."));
      return api.put(`/courses/${courseId}/outcome-threshold`, { threshold: t });
    },
    onSuccess: () => { qc.invalidateQueries({ queryKey: ["courses"] }); refresh(); setThr(null); toast.success("Eşik kaydedildi."); },
    onError: (e) => toast.error(errorText(e)),
  });
  const bologna = useMutation({
    mutationFn: () => api.post<Outcome[]>(`/courses/${courseId}/outcomes/bologna`),
    onSuccess: () => { refresh(); toast.success("Bologna'daki çıktılar eklendi."); },
    onError: (e) => toast.error(errorText(e)),
  });

  const d = data.data;
  const list = d?.outcomes ?? [];
  const nextCode = `ÖÇ${list.length + 1}`;
  const canAdd = code.trim() !== "" && desc.trim() !== "" && !add.isPending;

  const askRemove = async (o: Outcome) => {
    const ok = await confirm({
      title: `${o.code} silinsin mi?`,
      message: "Bu çıktı dersten kaldırılır; sınavlarda bu çıktıya bağlanmış sorular da eşleşmesiz kalır.",
      confirmText: "Sil",
      tone: "danger",
    });
    if (ok) remove.mutate(o.id);
  };

  return (
    <Modal open={open} title="Öğrenim çıktıları" onClose={onClose} wide
      footer={<button className="btn-outline" onClick={onClose}>Kapat</button>}>
      {data.isLoading ? <Spinner /> : data.error ? <ErrorText error={data.error} /> : d && (
        <div className="space-y-4">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <p className="text-sm text-stone-500">
              <b className="font-semibold text-stone-800">{d.courseCode}</b> ders koduna kayıtlı; bu dersin bütün sınavlarında ve sonraki dönemlerde kullanılır.
            </p>
            {d.bolognaAvailable > 0 && (
              <button className="btn-gold btn-sm" disabled={bologna.isPending} onClick={() => bologna.mutate()}>
                Bologna'dan getir ({d.bolognaAvailable})
              </button>
            )}
          </div>

          {list.length === 0 ? (
            <div className="rounded-xl border border-stone-200 bg-stone-50/70 px-4 py-8 text-center">
              <div className="text-sm font-medium text-stone-700">Henüz öğrenim çıktısı yok</div>
              <div className="mt-1 text-xs text-stone-500">İlk çıktıyı aşağıdan ekleyin{d.bolognaAvailable > 0 ? " ya da Bologna listesinden getirin" : ""}.</div>
            </div>
          ) : (
            <ul className="divide-y divide-stone-100 overflow-hidden rounded-xl border border-stone-200">
              {list.map((o) => editing === o.id
                ? <EditRow key={o.id} outcome={o} saving={update.isPending} onCancel={() => setEditing(null)} onSave={(x) => update.mutate(x)} />
                : (
                  <li key={o.id} className="group flex items-start gap-3 bg-white px-4 py-3 transition hover:bg-stone-50/70">
                    <span className="mt-0.5 shrink-0 rounded-md bg-orange-50 px-2 py-0.5 text-xs font-semibold text-orange-700 ring-1 ring-inset ring-orange-200/70">{o.code}</span>
                    {o.version && o.version > 1 && <span className="mt-0.5 shrink-0 text-[11px] text-stone-400">v{o.version}</span>}
                    <p className="min-w-0 flex-1 text-sm leading-relaxed text-stone-800">{o.description}</p>
                    <div className="flex shrink-0 gap-0.5 opacity-60 transition group-hover:opacity-100">
                      <IconButton label={`${o.code} düzenle`} onClick={() => setEditing(o.id)}>
                        <path d="M4 20h4L18.5 9.5a2.1 2.1 0 0 0-3-3L5 17v3zM13.5 6.5l3 3" />
                      </IconButton>
                      <IconButton label={`${o.code} sil`} danger onClick={() => askRemove(o)}>
                        <path d="M4 7h16M10 11v6M14 11v6M5 7l1 12a2 2 0 0 0 2 2h8a2 2 0 0 0 2-2l1-12M9 7V4h6v3" />
                      </IconButton>
                    </div>
                  </li>
                ))}
            </ul>
          )}

          {/* [YZ] Başarı eşiği */}
          <div className="flex flex-wrap items-end gap-2 rounded-xl border border-stone-200 bg-stone-50/60 p-3">
            <div>
              <label className="label">Çıktı başarı eşiği (%)</label>
              <input className="input w-28" inputMode="decimal" placeholder="sistem" aria-label="Çıktı başarı eşiği"
                value={thr ?? (d.outcomeThreshold ?? "").toString()} onChange={(e) => setThr(e.target.value)} />
            </div>
            <button className="btn-outline btn-sm" disabled={thr === null || saveThr.isPending} onClick={() => saveThr.mutate()}>Eşiği kaydet</button>
            <p className="text-[11px] text-stone-400">Boş bırakırsanız yönetim panelindeki varsayılan eşik kullanılır. Eşiğin altındaki çıktılar raporda kırmızı gösterilir.</p>
          </div>
          <p className="text-[11px] text-stone-400">Sınavda kullanılmış bir çıktıyı düzenlerseniz yeni sürüm oluşturulur; eski sınavların raporları eski sürümle kalır.</p>

          {/* Yeni çıktı */}
          <form className="rounded-xl border border-dashed border-stone-300 p-3"
            onSubmit={(e) => { e.preventDefault(); if (canAdd) add.mutate(); }}>
            <div className="mb-2 text-xs font-medium text-stone-500">Yeni çıktı ekle</div>
            <div className="flex flex-wrap gap-2">
              <input className="input w-24" placeholder={nextCode} value={code} onChange={(e) => setCode(e.target.value)}
                onKeyDown={(e) => { if (e.key === "Tab" && !code.trim()) { setCode(nextCode); } }} aria-label="Çıktı kodu" />
              <input className="input min-w-[14rem] flex-1" placeholder="Öğrenci bu dersin sonunda…" value={desc}
                onChange={(e) => setDesc(e.target.value)} aria-label="Çıktının açıklaması" />
              <button type="submit" className="btn-primary" disabled={!canAdd}>Ekle</button>
            </div>
            <p className="mt-1.5 text-[11px] text-stone-400">Kod alanında Tab'a basarsanız {nextCode} otomatik yazılır · Enter ile eklenir.</p>
          </form>
        </div>
      )}
    </Modal>
  );
}

function EditRow({ outcome, saving, onSave, onCancel }: {
  outcome: Outcome; saving: boolean; onSave: (o: Outcome) => void; onCancel: () => void;
}) {
  const [code, setCode] = useState(outcome.code);
  const [desc, setDesc] = useState(outcome.description);
  const ok = code.trim() !== "" && desc.trim() !== "" && !saving;
  return (
    <li className="bg-orange-50/40 px-4 py-3">
      <form className="flex flex-wrap items-start gap-2"
        onSubmit={(e) => { e.preventDefault(); if (ok) onSave({ ...outcome, code, description: desc }); }}
        onKeyDown={(e) => e.key === "Escape" && (e.stopPropagation(), onCancel())}>
        <input className="input w-24" value={code} onChange={(e) => setCode(e.target.value)} aria-label="Çıktı kodu" />
        <textarea className="input min-h-[2.5rem] min-w-[14rem] flex-1 resize-y" rows={2} autoFocus value={desc}
          onChange={(e) => setDesc(e.target.value)} aria-label="Çıktının açıklaması"
          onKeyDown={(e) => { if (e.key === "Enter" && !e.shiftKey) { e.preventDefault(); if (ok) onSave({ ...outcome, code, description: desc }); } }} />
        <div className="flex gap-1.5">
          <button type="submit" className="btn-primary btn-sm" disabled={!ok}>Kaydet</button>
          <button type="button" className="btn-outline btn-sm" onClick={onCancel}>Vazgeç</button>
        </div>
      </form>
    </li>
  );
}

function IconButton({ label, danger, onClick, children }: { label: string; danger?: boolean; onClick: () => void; children: ReactNode }) {
  return (
    <button type="button" title={label} aria-label={label} onClick={onClick}
      className={`rounded-md p-1.5 text-stone-400 transition ${danger ? "hover:bg-red-50 hover:text-red-600" : "hover:bg-stone-100 hover:text-stone-800"}`}>
      <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4">
        {children}
      </svg>
    </button>
  );
}
