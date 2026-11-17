import { useEffect, useRef, useState } from "react";
import { useNavigate } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { AutoOutcomeItem, Outcome, OutcomesData } from "../../api/types";
import { useConfirm } from "../../components/feedback";
import AutoMatchModal from "./AutoMatchModal";
import { Alert, ErrorText, Spinner } from "../../components/ui";
import { StepFooter, StepHeader, type StepProps } from "./ExamWizardPage";

export default function Step5Outcomes({ exam, onBack }: StepProps) {
  const navigate = useNavigate();
  const qc = useQueryClient();
  const key = ["outcomes", exam.id];
  const data = useQuery({ queryKey: key, queryFn: () => api.get<OutcomesData>(`/exams/${exam.id}/outcomes`), staleTime: 0 });

  // kitapçık → soru no → seçili çıktı id'leri (kitapçıklarda soru sırası farklı olduğu için ayrı ayrı)
  const [maps, setMaps] = useState<Record<string, Record<number, Set<number>>>>({});
  const [booklet, setBooklet] = useState("A");
  // Kitapçıklar arası soru karşılıkları (Sınav ile Otomatik Eşleştir'den): kitapçık → (ilk kitapçık soru → o kitapçık soru)
  const [links, setLinks] = useState<Record<string, Record<number, number>> | null>(null);
  const [autoOpen, setAutoOpen] = useState(false);
  const map = maps[booklet] ?? {};
  const firstBooklet = data.data?.booklets?.[0] ?? "A";
  /**
   * Seçili kitapçıkta soruların çıktılarını değiştirir. İlk kitapçıkta (A) yapılan değişiklik, karşılığı bilinen
   * diğer kitapçık sorularına da uygulanır; diğer kitapçıklardaki değişiklik yalnızca o kitapçığı etkiler.
   */
  const change = (qs: number[], id: number, on: boolean) =>
    setMaps((all) => {
      const next = { ...all };
      const apply = (b: string, q: number) => {
        const m = { ...(next[b] ?? {}) };
        const s = new Set(m[q] ?? []);
        if (on) s.add(id);
        else s.delete(id);
        m[q] = s;
        next[b] = m;
      };
      for (const q of qs) {
        apply(booklet, q);
        if (booklet === firstBooklet && links)
          for (const [b, l] of Object.entries(links)) if (l[q]) apply(b, l[q]);
      }
      return next;
    });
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
    const bks = data.data.booklets?.length ? data.data.booklets : ["A"];
    setBooklet((b) => (bks.includes(b) ? b : bks[0]));
    setMaps((prev) => {
      if (Object.keys(prev).length > 0) return prev; // ekrandaki seçimleri koru
      const all: Record<string, Record<number, Set<number>>> = {};
      bks.forEach((b) => (all[b] = {}));
      data.data.map.forEach((x) => {
        const b = x.booklet || "A";
        (all[b] ??= {})[x.questionNo] = new Set(x.outcomeIds);
      });
      return all;
    });
    setLinks((prev) => prev ?? Object.fromEntries(Object.entries(data.data.links ?? {}).map(([b, l]) =>
      [b, Object.fromEntries(Object.entries(l).map(([a, o]) => [Number(a), o]))])));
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
      setMaps((all) => Object.fromEntries(Object.entries(all).map(([b, m]) => [b,
        Object.fromEntries(Object.entries(m).map(([q, s]) => [q, new Set([...s].filter((x) => x !== id))]))])));
      refresh();
    },
  });
  const bologna = useMutation({
    mutationFn: () => api.post<Outcome[]>(`/courses/${exam.courseId}/outcomes/bologna`),
    onSuccess: refresh,
  });
  const save = useMutation({
    mutationFn: () => api.put(`/exams/${exam.id}/outcomes`, {
      map: Object.entries(maps).flatMap(([b, m]) =>
        Object.entries(m).map(([q, s]) => ({ booklet: b, questionNo: Number(q), outcomeIds: [...s] }))),
      links: links ?? undefined,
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
  const booklets = d.booklets?.length ? d.booklets : ["A"];
  const multi = booklets.length > 1;
  // [SINAV] Karmada açık uçlu sorular yalnızca ilk kitapçıkta eşleştirilir; diğer kitapçıklarda yalnızca ÇS soruları vardır
  const qsOf = (b: string) => {
    const n = exam.method === "Mixed" && b !== booklets[0] ? exam.mcQuestionCount ?? d.questionCount : d.questionCount;
    return Array.from({ length: n }, (_, i) => i + 1);
  };
  const questions = qsOf(booklet);
  const mappedIn = (b: string) => qsOf(b).filter((q) => maps[b]?.[q]?.size).length;

  /** Gemini sonucunu seçimlere işler: her kitapçıktaki soruya Gemini'nin seçtiği çıktılar (öncekinin yerine). */
  const applyAuto = (items: AutoOutcomeItem[]) => {
    // Kitapçıklar arası soru karşılıklarını sakla (A'daki değişikliği diğer kitapçıklara yansıtmak ve rapordaki "Tümü" için)
    const first = booklets[0];
    const l: Record<string, Record<number, number>> = {};
    for (const it of items) {
      const a = it.booklet_mappings[first];
      if (!a) continue;
      for (const [b, q] of Object.entries(it.booklet_mappings)) if (b !== first) (l[b] ??= {})[a] = q;
    }
    setLinks(l);
    setMaps((all) => {
      const next = { ...all };
      for (const it of items)
        for (const [b, q] of Object.entries(it.booklet_mappings)) {
          if (!booklets.includes(b) || q < 1 || q > d.questionCount) continue;
          next[b] = { ...(next[b] ?? {}), [q]: new Set(it.outcome_ids) };
        }
      return next;
    });
  };
  const hasLinks = !!links && Object.values(links).some((l) => Object.keys(l).length > 0);

  const setOne = (q: number, id: number, on: boolean) => change([q], id, on);
  const setAll = (id: number, on: boolean) => change(questions, id, on);

  const askRemove = async (o: Outcome) => {
    const ok = await confirm({ title: "Çıktı silinsin mi?", message: `"${o.code}" bu dersten kaldırılacak.`, confirmText: "Sil", tone: "danger" });
    if (ok) remove.mutate(o.id);
  };

  const canAdd = code.trim() !== "" && desc.trim() !== "" && !add.isPending;
  const unmapped = questions.filter((q) => !(map[q]?.size));
  const mappedCount = questions.length - unmapped.length;
  const otherIncomplete = booklets.filter((b) => b !== booklet && mappedIn(b) < qsOf(b).length);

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
          <button className="btn-outline btn-sm gap-1.5" disabled={d.outcomes.length === 0} onClick={() => setAutoOpen(true)}
            title={d.outcomes.length === 0 ? "Önce dersin öğrenme çıktılarını ekleyin" : "Sınav kitapçıklarını (Word) yükleyip soruları çıktılarla otomatik eşleştirin"}>
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-3.5 w-3.5 text-orange-500">
              <path d="M12 3l1.8 4.7L18.5 9.5l-4.7 1.8L12 16l-1.8-4.7L5.5 9.5l4.7-1.8L12 3zM19 15l.8 2.2L22 18l-2.2.8L19 21l-.8-2.2L16 18l2.2-.8L19 15z" />
            </svg>
            Sınav ile Otomatik Eşleştir
          </button>
        </div>
      </div>

      {multi && (
        <div className="mt-4 flex flex-wrap items-center gap-3">
          <span className="text-sm font-medium text-stone-600">Kitapçık</span>
          <div className="inline-flex rounded-lg border border-stone-200 bg-stone-50 p-0.5" role="tablist" aria-label="Kitapçık seçimi">
            {booklets.map((b) => {
              const n = mappedIn(b);
              const active = b === booklet;
              return (
                <button key={b} role="tab" aria-selected={active} onClick={() => setBooklet(b)}
                  className={`flex items-center gap-2 rounded-md px-3 py-1.5 text-sm transition ${active ? "bg-white font-semibold text-stone-900 shadow-sm ring-1 ring-stone-200" : "text-stone-500 hover:text-stone-800"}`}>
                  {b}
                  <span className={`text-[11px] tabular-nums ${n === qsOf(b).length ? "text-emerald-600" : active ? "text-stone-400" : "text-stone-400"}`}>
                    {n}/{qsOf(b).length}
                  </span>
                </button>
              );
            })}
          </div>
          <span className="text-xs text-stone-400">
            {hasLinks
              ? booklet === booklets[0]
                ? `${booklets[0]} kitapçığındaki değişiklikler diğer kitapçıklardaki karşılık sorulara da uygulanır.`
                : `Bu kitapçıktaki değişiklikler yalnızca ${booklet} kitapçığını etkiler.`
              : "Kitapçıklarda soru sırası farklı olduğundan her kitapçık ayrı eşleştirilir."}
          </span>
        </div>
      )}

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
              <div className="mt-3 flex flex-wrap gap-1.5" aria-label={multi ? `${booklet} kitapçığı soruları` : undefined}>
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
          <Alert kind="info">{multi && <b>{booklet} kitapçığı: </b>}{unmapped.length} soru henüz bir çıktıyla eşleştirilmedi ({unmapped.slice(0, 10).join(", ")}{unmapped.length > 10 ? "…" : ""}).</Alert>
        )}
        {d.outcomes.length > 0 && multi && otherIncomplete.length > 0 && (
          <Alert kind="info">
            {otherIncomplete.map((b) => `${b} kitapçığında ${qsOf(b).length - mappedIn(b)} soru`).join(", ")} henüz eşleştirilmedi. Kitapçık sekmesinden geçebilirsiniz.
          </Alert>
        )}
        <ErrorText error={save.error} />
      </div>

      {autoOpen && (
        <AutoMatchModal exam={exam} outcomes={d.outcomes} examBooklets={booklets} questionCount={d.questionCount}
          onClose={() => setAutoOpen(false)} onApply={applyAuto} />
      )}

      <StepFooter onBack={onBack}>
        <button className="btn-primary" disabled={d.outcomes.length === 0 || save.isPending} onClick={() => save.mutate()}>
          Kaydet ve Analizi Gör →
        </button>
      </StepFooter>
    </div>
  );
}
