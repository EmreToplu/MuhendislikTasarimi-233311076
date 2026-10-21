import { useEffect, useRef, useState } from "react";
import { useNavigate } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { Outcome, OutcomesData } from "../../api/types";
import { useConfirm } from "../../components/feedback";
import { Alert, ErrorText, Spinner } from "../../components/ui";
import { StepFooter, StepHeader, type StepProps } from "./ExamWizardPage";

export default function Step5Outcomes({ exam, onBack }: StepProps) {
  const navigate = useNavigate();
  const qc = useQueryClient();
  const key = ["outcomes", exam.id];
  const data = useQuery({ queryKey: key, queryFn: () => api.get<OutcomesData>(`/exams/${exam.id}/outcomes`), staleTime: 0 });

  // soru no → seçili çıktı id'leri
  const [map, setMap] = useState<Record<number, Set<number>>>({});
  const [code, setCode] = useState("");
  const [desc, setDesc] = useState("");
  const confirm = useConfirm();
  // Sürükleyerek seçim: basılan çipin durumuna göre ekle/kaldır modu
  const drag = useRef<{ id: number; on: boolean } | null>(null);
  useEffect(() => {
    const up = () => (drag.current = null);
    window.addEventListener("mouseup", up);
    return () => window.removeEventListener("mouseup", up);
  }, []);

  useEffect(() => {
    if (!data.data) return;
    setMap((prev) => {
      if (Object.keys(prev).length > 0) return prev; // ekrandaki seçimleri koru
      const m: Record<number, Set<number>> = {};
      data.data.map.forEach((x) => (m[x.questionNo] = new Set(x.outcomeIds)));
      return m;
    });
  }, [data.data]);

  const refresh = () => qc.invalidateQueries({ queryKey: key });

  const add = useMutation({
    mutationFn: () => api.post<Outcome>(`/courses/${exam.courseId}/outcomes`, { code, description: desc }),
    onSuccess: () => {
      setCode("");
      setDesc("");
      refresh();
    },
  });
  const remove = useMutation({
    mutationFn: (id: number) => api.del(`/courses/${exam.courseId}/outcomes/${id}`),
    onSuccess: (_r, id) => {
      setMap((m) => Object.fromEntries(Object.entries(m).map(([q, s]) => [q, new Set([...s].filter((x) => x !== id))])));
      refresh();
    },
  });
  const bologna = useMutation({
    mutationFn: () => api.post<Outcome[]>(`/courses/${exam.courseId}/outcomes/bologna`),
    onSuccess: refresh,
  });
  const save = useMutation({
    mutationFn: () => api.put(`/exams/${exam.id}/outcomes`, {
      map: Object.entries(map).map(([q, s]) => ({ questionNo: Number(q), outcomeIds: [...s] })),
    }),
    onSuccess: async () => {
      await qc.invalidateQueries({ queryKey: ["exam", String(exam.id)] });
      qc.invalidateQueries({ queryKey: ["course", String(exam.courseId)] });
      navigate(`/sinav/${exam.id}/rapor`);
    },
  });

  if (data.isLoading) return <Spinner />;
  if (data.error) return <ErrorText error={data.error} />;
  const d = data.data!;
  const questions = Array.from({ length: d.questionCount }, (_, i) => i + 1);

  const setOne = (q: number, id: number, on: boolean) =>
    setMap((m) => {
      const s = new Set(m[q] ?? []);
      if (on) s.add(id);
      else s.delete(id);
      return { ...m, [q]: s };
    });

  const setAll = (id: number, on: boolean) =>
    setMap((m) => {
      const n = { ...m };
      questions.forEach((q) => {
        const s = new Set(n[q] ?? []);
        if (on) s.add(id);
        else s.delete(id);
        n[q] = s;
      });
      return n;
    });

  const askRemove = async (o: Outcome) => {
    const ok = await confirm({ title: "Çıktı silinsin mi?", message: `"${o.code}" bu dersten kaldırılacak.`, confirmText: "Sil", tone: "danger" });
    if (ok) remove.mutate(o.id);
  };

  const canAdd = code.trim() !== "" && desc.trim() !== "" && !add.isPending;
  const unmapped = questions.filter((q) => !(map[q]?.size));
  const mappedCount = questions.length - unmapped.length;

  return (
    <div className="card p-6 sm:p-8">
      <StepHeader no={5} title="Öğrenme Çıktıları">
        <b className="text-stone-700">{d.courseCode}</b> dersinin öğrenme çıktılarını tanımlayın ve her çıktının hangi sorularla ölçüldüğünü işaretleyin.
        Çıktılar ders koduna kaydedilir; sonraki sınav ve dönemlerde hazır gelir.
      </StepHeader>

      <div className="mt-6 flex flex-wrap items-end justify-between gap-3">
        <div>
          <h3 className="font-semibold text-stone-900">Dersin öğrenme çıktıları</h3>
          <p className="mt-0.5 text-xs text-stone-500">
            Soru numaralarına tıklayarak seçin; basılı tutup sürükleyerek birden fazla soruyu tek seferde işaretleyebilirsiniz.
          </p>
        </div>
        <div className="flex items-center gap-3">
          {d.outcomes.length > 0 && (
            <span className="text-xs text-stone-500">
              <b className="tabular-nums text-stone-800">{mappedCount}</b> / {questions.length} soru eşleşti
            </span>
          )}
          {d.bolognaAvailable > 0 && (
            <button className="btn-gold btn-sm" disabled={bologna.isPending} onClick={() => bologna.mutate()}>
              Bologna'dan getir ({d.bolognaAvailable})
            </button>
          )}
        </div>
      </div>

      <div className="mt-4 space-y-3 select-none">
        {d.outcomes.map((o) => {
          const count = questions.filter((q) => map[q]?.has(o.id)).length;
          return (
            <div key={o.id} className="rounded-xl border border-stone-200 bg-white p-4 transition hover:border-stone-300">
              <div className="flex flex-wrap items-start gap-3">
                <span className="mt-0.5 shrink-0 rounded-md bg-orange-50 px-2 py-0.5 text-xs font-semibold text-orange-700 ring-1 ring-inset ring-orange-200/70">{o.code}</span>
                <p className="min-w-0 flex-1 text-sm text-stone-800">{o.description}</p>
                <div className="flex shrink-0 items-center gap-1 text-xs">
                  <span className={`mr-2 tabular-nums ${count ? "text-stone-600" : "text-stone-400"}`}>{count} soru</span>
                  <button className="rounded-md px-2 py-1 text-stone-500 hover:bg-stone-100 hover:text-stone-800" onClick={() => setAll(o.id, true)}>Tümü</button>
                  <button className="rounded-md px-2 py-1 text-stone-500 hover:bg-stone-100 hover:text-stone-800 disabled:opacity-40" disabled={!count} onClick={() => setAll(o.id, false)}>Temizle</button>
                  <button title="Çıktıyı sil" aria-label={`${o.code} çıktısını sil`} className="ml-1 rounded-md p-1.5 text-stone-400 hover:bg-red-50 hover:text-red-600" onClick={() => askRemove(o)}>
                    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4">
                      <path d="M4 7h16M10 11v6M14 11v6M5 7l1 12a2 2 0 0 0 2 2h8a2 2 0 0 0 2-2l1-12M9 7V4h6v3" />
                    </svg>
                  </button>
                </div>
              </div>
              <div className="mt-3 flex flex-wrap gap-1.5">
                {questions.map((q) => {
                  const on = map[q]?.has(o.id) ?? false;
                  return (
                    <button key={q} type="button" aria-pressed={on} aria-label={`${q}. soru ${o.code}`}
                      onMouseDown={(e) => { e.preventDefault(); drag.current = { id: o.id, on: !on }; setOne(q, o.id, !on); }}
                      onMouseEnter={() => { const g = drag.current; if (g && g.id === o.id) setOne(q, o.id, g.on); }}
                      onKeyDown={(e) => { if (e.key === "Enter" || e.key === " ") { e.preventDefault(); setOne(q, o.id, !on); } }}
                      className={`h-8 w-9 rounded-md text-xs font-medium tabular-nums transition ${on
                        ? "bg-orange-500 text-white shadow-sm hover:bg-orange-600"
                        : "border border-stone-200 bg-white text-stone-500 hover:border-orange-300 hover:text-orange-700"}`}>
                      {q}
                    </button>
                  );
                })}
              </div>
            </div>
          );
        })}

        {d.outcomes.length === 0 && (
          <div className="rounded-xl border border-stone-200 bg-stone-50/60 px-4 py-6 text-center text-sm text-stone-500">
            {d.bolognaAvailable > 0
              ? "Henüz çıktı yok. Bologna'dan getirebilir ya da aşağıdan elle ekleyebilirsiniz."
              : "Bu ders kodu Bologna listesinde bulunamadı. İlk çıktıyı aşağıdan ekleyin."}
          </div>
        )}

        {/* Yeni çıktı */}
        <form className="flex flex-wrap items-center gap-2 rounded-xl border border-dashed border-stone-300 p-3"
          onSubmit={(e) => { e.preventDefault(); if (canAdd) add.mutate(); }}>
          <span className="px-1 text-sm font-medium text-stone-600">Yeni çıktı</span>
          <input className="input w-24" placeholder={`ÖÇ${d.outcomes.length + 1}`} value={code} onChange={(e) => setCode(e.target.value)} />
          <input className="input min-w-[12rem] flex-1" placeholder="Çıktının açıklaması" value={desc} onChange={(e) => setDesc(e.target.value)} />
          <button type="submit" className="btn-outline" disabled={!canAdd}>+ Ekle</button>
        </form>
        <ErrorText error={add.error || bologna.error || remove.error} />
      </div>

      <div className="mt-4 space-y-2">
        {d.outcomes.length > 0 && unmapped.length > 0 && (
          <Alert kind="info">{unmapped.length} soru henüz bir çıktıyla eşleştirilmedi ({unmapped.slice(0, 10).join(", ")}{unmapped.length > 10 ? "…" : ""}).</Alert>
        )}
        <ErrorText error={save.error} />
      </div>

      <StepFooter onBack={onBack}>
        <button className="btn-primary" disabled={d.outcomes.length === 0 || save.isPending} onClick={() => save.mutate()}>
          Kaydet ve Analizi Gör →
        </button>
      </StepFooter>
    </div>
  );
}
