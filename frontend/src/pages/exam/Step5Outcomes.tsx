import { useEffect, useRef, useState } from "react";
import { useNavigate } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { AutoOutcomeItem, Outcome, OutcomesData } from "../../api/types";
import { useConfirm } from "../../components/feedback";
import AutoMatchModal from "./AutoMatchModal";
import { Alert, ErrorText, Modal, Spinner } from "../../components/ui";
import { AiDisclaimer, AI_DISABLED_TEXT, useAiStatus } from "../../components/yz";
import { effectiveWeights, manualLink, resetWeights, toDto, type LinkMap, type LinkMeta } from "./outcomeLinks";
import { StepFooter, StepHeader, type StepProps } from "./ExamWizardPage";

export default function Step5Outcomes({ exam, onBack }: StepProps) {
  const navigate = useNavigate();
  const qc = useQueryClient();
  const ai = useAiStatus();
  const key = ["outcomes", exam.id];
  const data = useQuery({ queryKey: key, queryFn: () => api.get<OutcomesData>(`/exams/${exam.id}/outcomes`), staleTime: 0 });

  // kitapçık → soru no → seçili çıktı id'leri (kitapçıklarda soru sırası farklı olduğu için ayrı ayrı)
  const [maps, setMaps] = useState<LinkMap>({});
  const [detail, setDetail] = useState<number | null>(null);   // [YZ] ayrıntı/ağırlık penceresi: soru no
  const [warnOpen, setWarnOpen] = useState(false);              // [YZ] onaysız öneri uyarısı
  const [booklet, setBooklet] = useState("A");
  // Kitapçıklar arası soru karşılıkları (Sınav ile Otomatik Eşleştir'den): kitapçık → (ilk kitapçık soru → o kitapçık soru)
  const [links, setLinks] = useState<Record<string, Record<number, number>> | null>(null);
  const [optionMaps, setOptionMaps] = useState<Record<string, Record<number, string>> | null>(null);
  const [autoOpen, setAutoOpen] = useState(false);
  const map = maps[booklet] ?? {};
  const firstBooklet = data.data?.booklets?.[0] ?? "A";
  /**
   * Seçili kitapçıkta soruların çıktılarını değiştirir. İlk kitapçıkta (A) yapılan değişiklik, karşılığı bilinen
   * diğer kitapçık sorularına da uygulanır; diğer kitapçıklardaki değişiklik yalnızca o kitapçığı etkiler.
   */
  const change = (qs: number[], id: number, on: boolean) =>
    setMaps((all) => {
      const next: LinkMap = {};
      for (const [b, m] of Object.entries(all)) next[b] = Object.fromEntries(Object.entries(m).map(([q, o]) => [q, { ...o }]));
      const apply = (b: string, q: number) => {
        const m = (next[b] ??= {});
        const cur = (m[q] ??= {});
        if (on) { if (!cur[id]) cur[id] = manualLink(); }
        else delete cur[id];
        resetWeights(cur);   // bağlantı kümesi değişince ağırlıklar varsayılana döner
      };
      for (const q of qs) {
        apply(booklet, q);
        if (booklet === firstBooklet && links)
          for (const [b, l] of Object.entries(links)) if (l[q]) apply(b, l[q]);
      }
      return next;
    });
  /** [YZ] Bir sorudaki tek bağlantıyı günceller (ilişki türü, ağırlık, onay); YZ önerisi düzenlenirse "YZ düzenlendi" olur. */
  const patch = (q: number, id: number, f: (l: LinkMeta) => void) =>
    setMaps((all) => {
      const cur = { ...(all[booklet]?.[q] ?? {}) };
      for (const k of Object.keys(cur)) cur[Number(k)] = { ...cur[Number(k)] };
      if (!cur[id]) return all;
      f(cur[id]);
      return { ...all, [booklet]: { ...(all[booklet] ?? {}), [q]: cur } };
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
      const all: LinkMap = {};
      bks.forEach((b) => (all[b] = {}));
      data.data.map.forEach((x) => {
        const b = x.booklet || "A";
        const row: Record<number, LinkMeta> = {};
        if (x.links?.length) for (const l of x.links) row[l.outcomeId] = { relation: l.relation, weight: l.weight, source: l.source, approved: l.approved, rationale: l.rationale ?? "" };
        else for (const id of x.outcomeIds) row[id] = manualLink();
        (all[b] ??= {})[x.questionNo] = row;
      });
      return all;
    });
    setLinks((prev) => prev ?? Object.fromEntries(Object.entries(data.data.links ?? {}).map(([b, l]) =>
      [b, Object.fromEntries(Object.entries(l).map(([a, o]) => [Number(a), o]))])));
  }, [data.data]);

  const refresh = () => qc.invalidateQueries({ queryKey: key });

  // [YZ] Yapay zekâ bir kez çalıştıysa ve sonuç henüz kaydedilmediyse öneriler sayfa açılınca geri yüklenir
  const applyRef = useRef<((items: AutoOutcomeItem[], om: Record<string, Record<number, string>>) => void) | null>(null);
  const restoredRef = useRef(false);
  const [restoredAt, setRestoredAt] = useState<string | null>(null);
  useEffect(() => {
    const am = data.data?.lastAutoMatch;
    if (restoredRef.current || !am || am.applied || Object.keys(maps).length === 0 || !applyRef.current) return;
    restoredRef.current = true;
    const om = Object.fromEntries(Object.entries(am.optionMaps ?? {}).map(([b, m]) => [b, Object.fromEntries(Object.entries(m).map(([q, v]) => [Number(q), v]))]));
    applyRef.current(am.result.items, om);
    setRestoredAt(am.at);
  }, [data.data, maps]);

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
        Object.fromEntries(Object.entries(m).map(([q, s]) => [q, Object.fromEntries(Object.entries(s).filter(([k]) => Number(k) !== id))]))])));
      refresh();
    },
  });
  const save = useMutation({
    mutationFn: (approveAll: boolean) => api.put(`/exams/${exam.id}/outcomes`, {
      map: Object.entries(maps).flatMap(([b, m]) =>
        Object.entries(m).map(([q, s]) => ({
          booklet: b, questionNo: Number(q), outcomeIds: Object.keys(s).map(Number),
          links: Object.entries(s).map(([id, l]) => toDto(Number(id), approveAll ? { ...l, approved: true } : l)),
        }))),
      links: links ?? undefined,
      optionMaps: optionMaps ?? undefined,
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
  const mappedIn = (b: string) => qsOf(b).filter((q) => Object.keys(maps[b]?.[q] ?? {}).length).length;
  const pending = Object.values(maps).reduce((a, m) => a + Object.values(m).reduce((c, o) => c + Object.values(o).filter((l) => !l.approved).length, 0), 0);
  /** Tüm onay bekleyen yapay zekâ önerilerini kabul eder (kaydetmek için yine "Kaydet ve Analizi Gör"). */
  const approveAllPending = () => setMaps((all) => Object.fromEntries(Object.entries(all).map(([b, m]) =>
    [b, Object.fromEntries(Object.entries(m).map(([q, o]) => [q, Object.fromEntries(Object.entries(o).map(([id, l]) => [id, { ...l, approved: true }]))]))])));

  /** Gemini sonucunu seçimlere işler: her kitapçıktaki soruya Gemini'nin seçtiği çıktılar (öncekinin yerine). */
  applyRef.current = (items, om) => applyAuto(items, om);
  const applyAuto = (items: AutoOutcomeItem[], om: Record<string, Record<number, string>>) => {
    setOptionMaps(om);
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
          // YZ önerisi: birincil + ikincil, gerekçeyle; öğretim elemanı onaylayana kadar "öneri"
          const row: Record<number, LinkMeta> = {};
          const primary = it.primary_outcome_id ?? it.outcome_ids[0];
          for (const id of it.outcome_ids)
            row[id] = { relation: id === primary ? 0 : 1, weight: null, source: 1, approved: false, rationale: it.rationale ?? it.confidence_reason ?? "" };
          next[b] = { ...(next[b] ?? {}), [q]: row };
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
  const unmapped = questions.filter((q) => !Object.keys(map[q] ?? {}).length);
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
          <button data-tour="otomatik-eslestir" className="btn-outline btn-sm gap-1.5" disabled={d.outcomes.length === 0 || !ai.enabled} onClick={() => setAutoOpen(true)}
            title={!ai.enabled ? AI_DISABLED_TEXT : d.outcomes.length === 0 ? "Önce dersin öğrenme çıktılarını ekleyin" : "Sınav kitapçıklarını (Word) yükleyip soruları çıktılarla otomatik eşleştirin"}>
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

      <div data-tour="cikti-kart" className="mt-4 space-y-3 select-none">
        {d.outcomes.map((o) => {
          const count = questions.filter((q) => map[q]?.[o.id]).length;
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
                  const l = map[q]?.[o.id];
                  const on = !!l;
                  // birincil: dolu turuncu · ikincil: turuncu çerçeveli · onaysız öneri: kesikli çerçeve
                  const style = !l
                    ? "border border-stone-200 bg-white text-stone-500 hover:border-orange-300 hover:text-orange-700"
                    : !l.approved
                      ? "border border-dashed border-orange-400 bg-orange-50/60 text-orange-700 hover:bg-orange-100"
                      : l.relation === 1
                        ? "border-2 border-orange-500 bg-white text-orange-700 hover:bg-orange-50"
                        : "bg-orange-500 text-white shadow-sm hover:bg-orange-600";
                  return (
                    <button key={q} type="button" aria-pressed={on} aria-label={`${q}. soru ${o.code}`}
                      title={l ? `${l.relation === 1 ? "İkincil" : "Birincil"}${l.approved ? "" : " (öneri)"} — ayrıntı için tıklayın` : undefined}
                      onMouseDown={(e) => { e.preventDefault(); if (on) { setDetail(q); return; } drag.current = { id: o.id, on: true }; setOne(q, o.id, true); }}
                      onMouseEnter={() => { const g = drag.current; if (g && g.id === o.id) setOne(q, o.id, g.on); }}
                      onKeyDown={(e) => { if (e.key === "Enter" || e.key === " ") { e.preventDefault(); if (on) setDetail(q); else setOne(q, o.id, true); } }}
                      className={`h-8 w-9 rounded-md text-xs font-medium tabular-nums transition ${style}`}>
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
            Bu ders için sistemde kayıtlı öğrenim çıktısı yok (bölüm kataloğunda da bulunamadı). İlk çıktıyı aşağıdan ekleyin.
          </div>
        )}

        {/* Yeni çıktı */}
        <form data-tour="yeni-cikti" className="flex flex-wrap items-center gap-2 rounded-xl border border-dashed border-stone-300 p-3"
          onSubmit={(e) => { e.preventDefault(); if (canAdd) add.mutate(); }}>
          <span className="px-1 text-sm font-medium text-stone-600">Yeni çıktı</span>
          <input className="input w-24" placeholder={`ÖÇ${d.outcomes.length + 1}`} value={code} onChange={(e) => setCode(e.target.value)} />
          <input className="input min-w-[12rem] flex-1" placeholder="Çıktının açıklaması" value={desc} onChange={(e) => setDesc(e.target.value)} />
          <button type="submit" className="btn-outline" disabled={!canAdd}>+ Ekle</button>
        </form>
        <ErrorText error={add.error || remove.error} />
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

      {(d.retired?.length ?? 0) > 0 && (
        <p className="mt-3 text-xs text-stone-500">
          Eski sürümlerde eşleşmiş çıktılar korunur (raporlarda eski sürüm gösterilir):{" "}
          {d.retired!.map((r) => `${r.code} v${r.version} (${r.booklet}: ${r.questions.join(", ")})`).join(" · ")}
        </p>
      )}
      {restoredAt && (
        <div className="mt-3"><Alert kind="info">
          {new Date(restoredAt).toLocaleString("tr-TR", { dateStyle: "short", timeStyle: "short" })} tarihli yapay zekâ eşleştirmesi geri yüklendi (henüz kaydedilmemişti).
        </Alert></div>
      )}
      {pending > 0 && (
        <div className="mt-3 flex flex-wrap items-center gap-3">
          <p className="text-xs text-orange-700">{pending} yapay zekâ önerisi onay bekliyor (kesikli çerçeveli sorular). Soruya tıklayarak kabul edin, düzenleyin ya da silin.</p>
          <button className="btn-outline btn-sm" onClick={approveAllPending}>Tümünü kabul et</button>
        </div>
      )}
      {Object.values(maps).some((m) => Object.values(m).some((o) => Object.values(o).some((l) => l.source > 0))) && <AiDisclaimer className="mt-2" />}

      <Modal wide open={detail != null} title={detail != null ? `${detail}. soru — çıktı eşleştirmesi` : ""} onClose={() => setDetail(null)}
        footer={<>
          <button className="btn-outline btn-sm" onClick={() => detail != null && setMaps((all) => {
            const cur = { ...(all[booklet]?.[detail] ?? {}) };
            for (const k of Object.keys(cur)) cur[Number(k)] = { ...cur[Number(k)], weight: null };
            return { ...all, [booklet]: { ...(all[booklet] ?? {}), [detail]: cur } };
          })}>Ağırlıkları varsayılana döndür</button>
          <button className="btn-primary btn-sm" onClick={() => setDetail(null)}>Tamam</button>
        </>}>
        {detail != null && (() => {
          const row = map[detail] ?? {};
          const ids = Object.keys(row).map(Number);
          const w = effectiveWeights(ids.map((id) => row[id]));
          if (ids.length === 0) return <p className="text-sm text-stone-500">Bu soruda eşleştirme kalmadı.</p>;
          return (
            <div className="space-y-3">
              <p className="text-xs text-stone-500">Bir sorunun çıktı ağırlıkları toplamı %100'dür (değiştirirseniz otomatik normalize edilir). Varsayılan: yalnız birincil varsa eşit; birincil + ikincil varsa %70 / %30.</p>
              {ids.map((id, i) => {
                const l = row[id];
                const oc = d.outcomes.find((x) => x.id === id);
                return (
                  <div key={id} className={`rounded-lg border p-3 ${l.approved ? "border-stone-200" : "border-dashed border-orange-400 bg-orange-50/40"}`}>
                    <div className="flex flex-wrap items-center gap-2">
                      <span className="rounded-md bg-orange-50 px-2 py-0.5 text-xs font-semibold text-orange-700 ring-1 ring-inset ring-orange-200/70">{oc?.code}</span>
                      <select className="input w-28 py-1 text-xs" value={l.relation} aria-label="İlişki türü"
                        onChange={(e) => {
                          const rel = Number(e.target.value) as 0 | 1;
                          setMaps((all) => {
                            const cur = { ...(all[booklet]?.[detail] ?? {}) };
                            for (const k of Object.keys(cur)) cur[Number(k)] = { ...cur[Number(k)], weight: null };
                            cur[id] = { ...cur[id], relation: rel, approved: true, source: cur[id].source === 1 ? 2 : cur[id].source };
                            return { ...all, [booklet]: { ...(all[booklet] ?? {}), [detail]: cur } };
                          });
                        }}>
                        <option value={0}>Birincil</option><option value={1}>İkincil</option>
                      </select>
                      <label className="flex items-center gap-1 text-xs text-stone-600">Ağırlık %
                        <input type="number" min={0} max={100} step={1} className="input w-20 py-1 text-xs" value={Math.round(w[i] * 1000) / 10}
                          onChange={(e) => {
                            const v = Math.min(100, Math.max(0, Number(e.target.value))) / 100;
                            setMaps((all) => {
                              const cur = { ...(all[booklet]?.[detail] ?? {}) };
                              ids.forEach((k, j) => (cur[k] = { ...cur[k], weight: k === id ? v : w[j] }));
                              cur[id] = { ...cur[id], approved: true, source: cur[id].source === 1 ? 2 : cur[id].source };
                              return { ...all, [booklet]: { ...(all[booklet] ?? {}), [detail]: cur } };
                            });
                          }} />
                      </label>
                      <span className="text-[11px] text-stone-400">{["Elle", "Yapay zekâ önerisi", "Yapay zekâ önerisi (düzenlendi)"][l.source]}{!l.approved && " · onay bekliyor"}</span>
                      <div className="ml-auto flex gap-1">
                        {!l.approved && <button className="btn-outline btn-sm" onClick={() => patch(detail, id, (x) => { x.approved = true; })}>Kabul et</button>}
                        <button className="btn-outline btn-sm text-red-600" onClick={() => change([detail], id, false)}>Sil</button>
                      </div>
                    </div>
                    {l.rationale && <p className="mt-2 text-xs text-stone-600">Gerekçe: {l.rationale}</p>}
                  </div>
                );
              })}
              {ids.some((id) => row[id].source > 0) && <AiDisclaimer />}
            </div>
          );
        })()}
      </Modal>

      <Modal open={warnOpen} title="Onaylanmamış öneriler var" onClose={() => setWarnOpen(false)}
        footer={<>
          <button className="btn-outline" onClick={() => setWarnOpen(false)}>Geri dön</button>
          <button className="btn-primary" disabled={save.isPending} onClick={() => { setWarnOpen(false); save.mutate(true); }}>Tümünü onayla ve kaydet</button>
        </>}>
        <p className="text-sm text-stone-700">{pending} yapay zekâ önerisi henüz onaylanmadı. Onaylanmamış öneriler raporda çıktı başarısına katılmaz. Hepsini onaylayıp kaydetmek ister misiniz, yoksa geri dönüp tek tek inceleyecek misiniz?</p>
        <AiDisclaimer className="mt-2" />
      </Modal>

      {autoOpen && (
        <AutoMatchModal exam={exam} outcomes={d.outcomes} examBooklets={booklets} questionCount={d.questionCount}
          saved={d.lastAutoMatch ?? null} onClose={() => setAutoOpen(false)}
          onApply={(items, om) => { restoredRef.current = true; setRestoredAt(null); applyAuto(items, om); refresh(); }} />
      )}

      <StepFooter onBack={onBack}>
        <button className="btn-primary" disabled={d.outcomes.length === 0 || save.isPending}
          onClick={() => (pending > 0 ? setWarnOpen(true) : save.mutate(false))}>
          Kaydet ve Analizi Gör →
        </button>
      </StepFooter>
    </div>
  );
}
