import { useEffect, useState } from "react";
import { useNavigate } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { Outcome, OutcomesData } from "../../api/types";
import { Alert, ErrorText, Spinner } from "../../components/ui";
import { StepFooter, type StepProps } from "./ExamWizardPage";

export default function Step5Outcomes({ exam, onBack }: StepProps) {
  const navigate = useNavigate();
  const qc = useQueryClient();
  const key = ["outcomes", exam.id];
  const data = useQuery({ queryKey: key, queryFn: () => api.get<OutcomesData>(`/exams/${exam.id}/outcomes`), staleTime: 0 });

  // soru no → seçili çıktı id'leri
  const [map, setMap] = useState<Record<number, Set<number>>>({});
  const [code, setCode] = useState("");
  const [desc, setDesc] = useState("");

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

  const toggle = (q: number, id: number) =>
    setMap((m) => {
      const s = new Set(m[q] ?? []);
      if (s.has(id)) s.delete(id);
      else s.add(id);
      return { ...m, [q]: s };
    });

  const toggleColumn = (id: number) => {
    const allOn = questions.every((q) => map[q]?.has(id));
    setMap((m) => {
      const n = { ...m };
      questions.forEach((q) => {
        const s = new Set(n[q] ?? []);
        if (allOn) s.delete(id);
        else s.add(id);
        n[q] = s;
      });
      return n;
    });
  };

  const unmapped = questions.filter((q) => !(map[q]?.size));

  return (
    <div className="card p-6">
      <h2>5. Öğrenme Çıktıları</h2>
      <p className="mt-1 text-sm text-stone-600">
        <b>{d.courseCode}</b> dersinin öğrenme çıktılarını tanımlayın ve her çıktının hangi sorularla ölçüldüğünü işaretleyin.
        Çıktılar ders koduna kaydedilir; sonraki sınav ve dönemlerde hazır gelir.
      </p>

      <div className="mt-5 grid gap-6 lg:grid-cols-[minmax(0,1fr)_minmax(0,1.4fr)]">
        {/* Çıktı listesi */}
        <section>
          <div className="flex items-center justify-between">
            <h3 className="font-semibold text-brand-dark">Dersin öğrenme çıktıları</h3>
            {d.bolognaAvailable > 0 && (
              <button className="btn-gold btn-sm" disabled={bologna.isPending} onClick={() => bologna.mutate()}>
                Bologna'dan getir ({d.bolognaAvailable})
              </button>
            )}
          </div>
          {d.bolognaAvailable === 0 && (
            <p className="mt-1 text-xs text-stone-500">Bu ders kodu Bologna listesinde bulunamadı; çıktıları elle ekleyin.</p>
          )}
          <ul className="mt-3 space-y-2">
            {d.outcomes.map((o) => (
              <li key={o.id} className="flex items-start gap-3 rounded-lg border border-stone-200 px-3 py-2">
                <span className="badge mt-0.5 bg-brand-dark text-white">{o.code}</span>
                <span className="flex-1 text-sm">{o.description}</span>
                <button className="text-xs text-red-600 hover:underline" onClick={() => remove.mutate(o.id)}>Sil</button>
              </li>
            ))}
            {d.outcomes.length === 0 && <li className="text-sm text-stone-500">Henüz çıktı yok.</li>}
          </ul>
          <div className="mt-3 flex gap-2">
            <input className="input w-24" placeholder={`ÖÇ${d.outcomes.length + 1}`} value={code} onChange={(e) => setCode(e.target.value)} />
            <input className="input flex-1" placeholder="Açıklama" value={desc} onChange={(e) => setDesc(e.target.value)} />
            <button className="btn-outline" disabled={!code.trim() || !desc.trim() || add.isPending} onClick={() => add.mutate()}>Ekle</button>
          </div>
          <div className="mt-2 space-y-2">
            <ErrorText error={add.error || bologna.error || remove.error} />
          </div>
        </section>

        {/* Soru × çıktı tablosu */}
        <section>
          <h3 className="font-semibold text-brand-dark">Hangi soru hangi çıktıyı ölçüyor?</h3>
          {d.outcomes.length === 0 ? (
            <p className="mt-3 text-sm text-stone-500">Önce en az bir öğrenme çıktısı ekleyin.</p>
          ) : (
            <div className="mt-3 max-h-[55vh] overflow-auto rounded-lg border border-stone-200">
              <table className="table">
                <thead>
                  <tr>
                    <th>Soru</th>
                    {d.outcomes.map((o) => (
                      <th key={o.id} className="text-center">
                        <button title={`${o.description} — tüm soruları seç/kaldır`} onClick={() => toggleColumn(o.id)} className="hover:underline">
                          {o.code}
                        </button>
                      </th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {questions.map((q) => (
                    <tr key={q}>
                      <td className="font-medium">{q}. soru</td>
                      {d.outcomes.map((o) => (
                        <td key={o.id} className="text-center">
                          <input type="checkbox" className="h-4 w-4 accent-brand-dark" checked={map[q]?.has(o.id) ?? false}
                            onChange={() => toggle(q, o.id)} aria-label={`${q}. soru ${o.code}`} />
                        </td>
                      ))}
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </section>
      </div>

      <div className="mt-4 space-y-2">
        {d.outcomes.length > 0 && unmapped.length > 0 && (
          <Alert kind="info">{unmapped.length} soru henüz bir çıktıyla eşleştirilmedi ({unmapped.slice(0, 10).join(", ")}{unmapped.length > 10 ? "…" : ""}).</Alert>
        )}
        <ErrorText error={save.error} />
      </div>

      <StepFooter onBack={onBack}>
        <button className="btn-gold" disabled={d.outcomes.length === 0 || save.isPending} onClick={() => save.mutate()}>
          Kaydet ve Analizi Gör →
        </button>
      </StepFooter>
    </div>
  );
}
