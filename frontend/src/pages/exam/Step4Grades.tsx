import { useEffect, useMemo, useRef, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { ExamProject, ExamType, GradesData, ProjectMode } from "../../api/types";
import { errorText, useConfirm, useToast } from "../../components/feedback";
import { GradeHistoryModal, HistoryButton, useReasonPrompt } from "../../components/GradeHistory"; // [SINAV]
import { ErrorText, FileDrop, Spinner, StatTile } from "../../components/ui";
import { COMPONENT_TYPES, examTypeLabel, fmt, parseNum } from "../../lib/labels";
import { StepFooter, StepHeader, type StepProps } from "./ExamWizardPage";
import { useDraft } from "./draft";

export default function Step4Grades(props: StepProps) {
  const { exam } = props;
  const data = useQuery({
    queryKey: ["grades", exam.id],
    queryFn: () => api.get<GradesData>(`/exams/${exam.id}/grades`),
  });
  if (data.isLoading) return <Spinner />;
  if (data.error) return <ErrorText error={data.error} />;
  return <Grades {...props} d={data.data!} />;
}

// ---------------------------------------------------------------- yardımcılar

interface Draft {
  /** resultId → öğrenciye özel bonus (ortak bonusa ek) */
  bonus: Record<number, number>;
  /** herkese verilen ortak bonus */
  common: number;
  /** açık uçlu: resultId → soru puanları (metin) */
  q: Record<number, string[]>;
}

type SortKey = "no" | "name" | "booklet" | "raw" | "final";
interface SortItem { key: SortKey; dir: "asc" | "desc" }

const isScore = (k: SortKey) => k === "raw" || k === "final";
/** Birlikte kullanılabilen sıralamalar: Ad+Kitapçık, Kitapçık+Puan, Puan+Ad. Öğrenci No tek başına. */
const compatible = (a: SortKey, b: SortKey) =>
  a !== "no" && b !== "no" && a !== b && !(isScore(a) && isScore(b));

function finalScore(base: number, projects: { mode: ProjectMode; weight: number; score: number | null }[], bonus: number) {
  const included = Math.min(100, projects.filter((p) => p.mode === "Include").reduce((s, p) => s + p.weight, 0));
  let s = (base * (100 - included)) / 100;
  for (const p of projects) s += ((p.score ?? 0) * p.weight) / 100;
  s += bonus;
  return Math.round(Math.min(100, Math.max(0, s)) * 100) / 100;
}

function stats(values: number[]) {
  if (values.length === 0) return { mean: 0, median: 0, std: 0, min: 0, max: 0 };
  const v = [...values].sort((a, b) => a - b);
  const mean = v.reduce((a, b) => a + b, 0) / v.length;
  const median = v.length % 2 ? v[(v.length - 1) / 2] : (v[v.length / 2 - 1] + v[v.length / 2]) / 2;
  const std = v.length > 1 ? Math.sqrt(v.reduce((s, x) => s + (x - mean) ** 2, 0) / (v.length - 1)) : 0;
  return { mean, median, std, min: v[0], max: v[v.length - 1] };
}

// ---------------------------------------------------------------- ana bileşen

function Grades({ exam, d, onDone, onBack }: StepProps & { d: GradesData }) {
  const qc = useQueryClient();
  const toast = useToast();
  const isMixed = d.method === "Mixed"; // [SINAV] karma: ÇS (optik) + açık uçlu
  const isOpen = d.method === "OpenEnded" || isMixed; // açık uçlu puan kutuları var
  const mcCount = d.mcQuestionCount ?? 0;
  const [askReason, reasonModal] = useReasonPrompt();
  const [historyOf, setHistoryOf] = useState<{ studentNo: string; fullName: string } | null>(null);
  const completed = exam.completedStep >= 5; // TODO-AUDIT: tamamlanmış sınavda değişiklik gerekçesi zorunlu

  const [dr, setDr, clearDraft] = useDraft<Draft>(`${exam.id}:grades`, () => ({
    bonus: Object.fromEntries(d.rows.map((r) => [r.resultId, r.bonus])),
    common: d.commonBonus,
    // Açık uçlu: girmeyen (G) öğrencinin kutuları boş; girilmiş 0 puan "0" olarak görünür
    q: Object.fromEntries(d.rows.map((r) => [r.resultId, r.questionScores.map((x) => (r.absent ? "" : String(x)))])),
  }));

  const [selected, setSelected] = useState<Set<number>>(new Set());
  const [bonusOpen, setBonusOpen] = useState(false);
  const [bonusAmount, setBonusAmount] = useState("5");
  const [projectOpen, setProjectOpen] = useState(() => d.projects.some((p) => p.isActive));
  const [sort, setSort] = useState<SortItem[]>([{ key: "no", dir: "asc" }]);
  const [filter, setFilter] = useState("");

  const activeProjects = d.projects.filter((p) => p.isActive);

  // ---- hesaplanan satırlar
  const computed = useMemo(() => d.rows.map((r) => {
    const indiv = dr.bonus[r.resultId] ?? 0;
    const qs = dr.q[r.resultId] ?? [];
    const openSum = qs.reduce((s, x) => s + (parseNum(x) ?? 0), 0);
    const raw = isOpen ? Math.round(((isMixed ? (r.mcScore ?? 0) : 0) + openSum) * 100) / 100 : r.rawScore;
    // Açık uçluda tüm puan kutuları boşsa öğrenci sınava girmedi (G) sayılır; çoktan seçmelide optik eşleşmesine göre.
    // Karmada optik kaydı olan öğrenci girmiş sayılır; optik kaydı yoksa açık uç puanı girilmişse girmiş sayılır.
    const absent = isMixed ? !r.hasOptical && qs.every((x) => x.trim() === "") : isOpen ? qs.every((x) => x.trim() === "") : r.absent;
    const final = absent ? null : finalScore(raw,
      activeProjects.map((p) => ({ mode: p.mode, weight: p.weight, score: r.projectScores[p.id] ?? null })),
      dr.common + indiv);
    return { row: r, raw, final, absent, totalBonus: dr.common + indiv };
  }), [d.rows, dr, isOpen, isMixed, activeProjects]);

  // ---- sıralama
  const sorted = useMemo(() => {
    const cmp = (a: (typeof computed)[number], b: (typeof computed)[number], k: SortItem) => {
      let v = 0;
      switch (k.key) {
        case "no": v = a.row.studentNo.localeCompare(b.row.studentNo, "tr", { numeric: true }); break;
        case "name": v = a.row.fullName.localeCompare(b.row.fullName, "tr"); break;
        case "booklet": v = (a.row.booklet ?? "~").localeCompare(b.row.booklet ?? "~", "tr"); break;
        case "raw": v = (a.absent ? -1 : a.raw) - (b.absent ? -1 : b.raw); break;
        case "final": v = (a.final ?? -1) - (b.final ?? -1); break;
      }
      return k.dir === "asc" ? v : -v;
    };
    const q = filter.trim().toLocaleLowerCase("tr");
    return computed
      .filter((c) => !q || c.row.studentNo.includes(q) || c.row.fullName.toLocaleLowerCase("tr").includes(q))
      .sort((a, b) => {
        for (const k of sort) {
          const v = cmp(a, b, k);
          if (v !== 0) return v;
        }
        return a.row.studentNo.localeCompare(b.row.studentNo, "tr", { numeric: true });
      });
  }, [computed, sort, filter]);

  const clickHeader = (key: SortKey) => {
    setSort((cur) => {
      const i = cur.findIndex((s) => s.key === key);
      const firstDir: "asc" | "desc" = isScore(key) ? "desc" : "asc";
      if (key === "no") return [{ key: "no", dir: i >= 0 && cur.length === 1 && cur[0].dir === "asc" ? "desc" : "asc" }];
      if (i >= 0) {
        // aynı başlık: yön değiştir; ikinci tıklamadan sonra sıralamadan çıkar
        if (cur[i].dir === firstDir) return cur.map((s, j) => (j === i ? { ...s, dir: firstDir === "asc" ? "desc" : "asc" } : s));
        const rest = cur.filter((_, j) => j !== i);
        return rest.length ? rest : [{ key: "no", dir: "asc" }];
      }
      const keep = cur.filter((s) => compatible(s.key, key)).slice(-1);
      return [...keep, { key, dir: firstDir }];
    });
  };

  // ---- seçim
  const toggleRow = (id: number) =>
    setSelected((s) => {
      const n = new Set(s);
      if (n.has(id)) n.delete(id);
      else n.add(id);
      return n;
    });

  // ---- bonus
  const amount = parseNum(bonusAmount) ?? 0;
  const addToSelected = () => {
    if (selected.size === 0) return toast.info("Önce tablodan öğrenci seçin (satıra tıklayarak).");
    if (!amount) return toast.warning("Eklenecek bonus puanını girin.");
    setDr((p) => {
      const bonus = { ...p.bonus };
      selected.forEach((id) => (bonus[id] = Math.round(((bonus[id] ?? 0) + amount) * 100) / 100));
      return { ...p, bonus };
    });
    toast.success(`Seçili ${selected.size} öğrenciye ${fmt(amount)} puan eklendi.`);
  };
  const addToAll = () => {
    if (!amount) return toast.warning("Eklenecek bonus puanını girin.");
    if (dr.common === amount) return toast.info(`Herkese zaten ${fmt(amount)} puan eklendi.`);
    const prev = dr.common;
    setDr((p) => ({ ...p, common: amount }));
    toast.success(prev ? `Ortak bonus ${fmt(prev)} yerine ${fmt(amount)} puan oldu.` : `Herkese ${fmt(amount)} puan eklendi.`);
  };
  const setRowTotalBonus = (id: number, total: number) =>
    setDr((p) => ({ ...p, bonus: { ...p.bonus, [id]: Math.round((total - p.common) * 100) / 100 } }));

  // ---- kaydet
  const invalidQ = isOpen && d.rows.some((r) => (dr.q[r.resultId] ?? []).some((x, i) => {
    const n = parseNum(x);
    return n !== null && (n < 0 || n > d.questionPoints[i]);
  }));

  const save = useMutation({
    mutationFn: async () => {
      let reason: string | null = null;
      if (completed) {
        reason = await askReason("Sınav sonuçları tamamlanmıştı; bu değişiklik not geçmişine gerekçesiyle kaydedilecek.");
        if (reason === null) throw new Error("Kaydetme iptal edildi.");
      }
      return api.put(`/exams/${exam.id}/grades`, {
      reason,
      commonBonus: dr.common,
      rows: d.rows.map((r) => ({
        resultId: r.resultId,
        bonus: dr.bonus[r.resultId] ?? 0,
        questionScores: isOpen ? (dr.q[r.resultId] ?? []).map((x) => parseNum(x) ?? 0) : null,
        // açık uçlu: hiç puan girilmemişse "girmedi"; boş bırakılan tek tük kutular 0 sayılır
        absent: isMixed ? !r.hasOptical && (dr.q[r.resultId] ?? []).every((x) => x.trim() === "")
          : isOpen ? (dr.q[r.resultId] ?? []).every((x) => x.trim() === "") : null,
      })),
      });
    },
    onSuccess: async () => {
      clearDraft();
      qc.removeQueries({ queryKey: ["grades", exam.id] });
      await onDone();
    },
  });

  // ---- özet
  const present = computed.filter((c) => c.final !== null);
  const st = stats(present.map((c) => c.final as number));

  const SortHead = ({ k, label, className = "" }: { k: SortKey; label: string; className?: string }) => {
    const i = sort.findIndex((s) => s.key === k);
    const s = sort[i];
    const hint = isScore(k) ? (s?.dir === "asc" ? "Küçükten büyüğe" : "Büyükten küçüğe") : s?.dir === "desc" ? "Z'den A'ya" : "A'dan Z'ye";
    return (
      <th className={className}>
        <button type="button" onClick={() => clickHeader(k)} title={s ? hint : "Sıralamak için tıklayın"}
          className={`inline-flex items-center gap-1 rounded px-1 -mx-1 transition hover:text-stone-900 ${s ? "text-orange-700" : ""}`}>
          {label}
          <span className="inline-flex w-4 flex-col items-center text-[10px] leading-none">
            {s ? (
              <>
                <span>{s.dir === "asc" ? "▲" : "▼"}</span>
                {sort.length > 1 && <span className="mt-px rounded bg-orange-100 px-0.5 text-[9px] text-orange-700">{i + 1}</span>}
              </>
            ) : <span className="text-stone-300">⇅</span>}
          </span>
        </button>
      </th>
    );
  };

  return (
    <div className="card p-6 sm:p-8">
      <StepHeader no={4} title={isOpen && !isMixed ? "Puan Girişi" : "Not Düzenleme"}
        actions={
          <div className="rounded-xl bg-orange-50 px-4 py-2 text-right">
            <div className="text-xs font-medium text-orange-700">Sınıf Ortalaması</div>
            <div className="text-xl font-semibold tabular-nums text-stone-900">{fmt(st.mean)}</div>
          </div>
        }>
        {isMixed
          ? "Çoktan seçmeli kısım optikten otomatik hesaplandı (ÇS puanı). Açık uçlu sorulardan alınan puanları kutulara girin; ham puan = ÇS + açık uçlu. Optik kaydı olmayan öğrenci, açık uçlu puanı girilirse sınava girmiş sayılır."
          : isOpen
          ? "Her öğrencinin her sorudan aldığı puanı girin. Hiç puan girilmeyen öğrenci sınava girmedi (G) sayılır; sıfır alan öğrenci için 0 yazın."
          : "Ham puanlar cevap anahtarıyla otomatik hesaplandı. İtiraz veya iptal durumlarında bonus sütunundan + / − puan verebilirsiniz."}
      </StepHeader>

      {/* Araç çubuğu: solda bonus, sağda proje notu (aç-kapa) */}
      <div className="mt-6 flex flex-wrap items-center gap-3">
        <button type="button" onClick={() => setBonusOpen((o) => !o)}
          className={bonusOpen ? "btn border border-orange-500 bg-orange-500 text-white hover:bg-orange-600" : "btn-outline"}>
          <svg viewBox="0 0 20 20" fill="currentColor" className="h-4 w-4"><path d="M10.75 4.75a.75.75 0 0 0-1.5 0v4.5h-4.5a.75.75 0 0 0 0 1.5h4.5v4.5a.75.75 0 0 0 1.5 0v-4.5h4.5a.75.75 0 0 0 0-1.5h-4.5v-4.5Z" /></svg>
          Bonus puan ekle
        </button>

        {bonusOpen && (
          <div className="flex flex-wrap items-center gap-2 animate-[toastIn_.15s_ease-out]">
            <div className="relative">
              <input className="input w-24 pr-9 text-center" value={bonusAmount} onChange={(e) => setBonusAmount(e.target.value)} inputMode="decimal" aria-label="Bonus puan" />
              <span className="pointer-events-none absolute right-3 top-1/2 -translate-y-1/2 text-xs text-stone-400">puan</span>
            </div>
            <button className="btn-outline" onClick={addToSelected}>
              Seçililere ekle{selected.size > 0 && <span className="rounded-full bg-orange-100 px-1.5 text-xs text-orange-700">{selected.size}</span>}
            </button>
            <button className="btn-outline" onClick={addToAll}>Herkese ekle</button>
          </div>
        )}

        {dr.common !== 0 && (
          <span className="inline-flex items-center gap-1.5 rounded-full border border-orange-200 bg-orange-50 py-1 pl-3 pr-1 text-xs font-medium text-orange-800">
            Herkese {dr.common > 0 ? "+" : ""}{fmt(dr.common)}
            <button className="rounded-full p-0.5 hover:bg-orange-100" aria-label="Ortak bonusu kaldır" title="Ortak bonusu kaldır"
              onClick={() => { setDr((p) => ({ ...p, common: 0 })); toast.info("Ortak bonus kaldırıldı."); }}>
              <svg viewBox="0 0 20 20" fill="currentColor" className="h-3.5 w-3.5"><path d="M6.3 5.3a1 1 0 0 0-1.4 1.4L8.6 10l-3.7 3.3a1 1 0 1 0 1.4 1.4L10 11.4l3.3 3.3a1 1 0 0 0 1.4-1.4L11.4 10l3.3-3.3a1 1 0 0 0-1.4-1.4L10 8.6 6.3 5.3Z" /></svg>
            </button>
          </span>
        )}

        <div className="ml-auto">
          <ProjectToggle examId={exam.id} projects={d.projects} open={projectOpen} setOpen={setProjectOpen} getReason={completed ? askReason : undefined} />
        </div>
      </div>

      {projectOpen && <ProjectsPanel examId={exam.id} projects={d.projects} onEmptyClose={() => setProjectOpen(false)} getReason={completed ? askReason : undefined} />}

      <div className="mt-5 flex flex-wrap items-center gap-3">
        <div className="relative w-full max-w-xs">
          <svg viewBox="0 0 20 20" fill="currentColor" className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-stone-400"><path fillRule="evenodd" clipRule="evenodd" d="M9 3.5a5.5 5.5 0 1 0 0 11 5.5 5.5 0 0 0 0-11ZM2 9a7 7 0 1 1 12.45 4.39l3.08 3.08a.75.75 0 1 1-1.06 1.06l-3.08-3.08A7 7 0 0 1 2 9Z" /></svg>
          <input className="input pl-9" placeholder="Öğrenci no veya ad ara…" value={filter} onChange={(e) => setFilter(e.target.value)} />
        </div>
        <span className="text-xs text-stone-500">Satıra tıklayarak öğrenci seçin</span>
        {selected.size > 0 && (
          <span className="ml-auto inline-flex items-center gap-2 text-sm text-stone-600">
            <b className="text-orange-700">{selected.size}</b> öğrenci seçili
            <button className="text-xs font-medium text-stone-500 underline-offset-2 hover:text-stone-900 hover:underline" onClick={() => setSelected(new Set())}>Temizle</button>
          </span>
        )}
      </div>

      <div className="table-wrap mt-3 max-h-[62vh]">
        <table className="table">
          <thead>
            <tr>
              <SortHead k="no" label="Öğrenci No" />
              <SortHead k="name" label="Ad Soyad" />
              {(!isOpen || isMixed) && (
                <>
                  <SortHead k="booklet" label="Kitapçık" className="text-center" />
                  <th className="text-center">D / Y / B</th>
                  {isMixed && <th className="text-center" title="Çoktan seçmeli kısmın otomatik puanı">ÇS puanı{d.mcTotalPoints != null && <span className="ml-0.5 font-normal text-stone-400">/{fmt(d.mcTotalPoints)}</span>}</th>}
                </>
              )}
              {isOpen && d.questionPoints.map((p, i) => <th key={i} className="text-center">S{(isMixed ? mcCount : 0) + i + 1}<span className="ml-0.5 font-normal text-stone-400">/{fmt(p)}</span></th>)}
              <SortHead k="raw" label="Ham Puan" className="text-right" />
              <th className="text-center">Bonus</th>
              {activeProjects.map((p) => (
                <th key={p.id} className="text-center" title={`${p.mode === "Include" ? "Sınava dahil" : "Üzerine ekle"} · etkisi ${fmt(p.weight)} puan`}>{p.name}</th>
              ))}
              <SortHead k="final" label="Nihai Puan" className="text-right" />
            </tr>
          </thead>
          <tbody>
            {sorted.map(({ row, raw, final, absent, totalBonus }) => {
              const sel = selected.has(row.resultId);
              const qs = dr.q[row.resultId] ?? [];
              return (
                <tr key={row.resultId} onClick={() => toggleRow(row.resultId)} aria-selected={sel}
                  className={`cursor-pointer select-none ${absent ? "text-stone-400" : ""} ${sel ? "[&>td]:!bg-orange-50 [&>td:first-child]:shadow-[inset_3px_0_0_#f97316]" : ""}`}>
                  <td className="font-mono text-[13px]">{row.studentNo}</td>
                  <td className={`whitespace-nowrap ${absent ? "" : "text-stone-900"}`}>
                    <span className="inline-flex items-center gap-1.5">{row.fullName}
                      <HistoryButton onClick={() => setHistoryOf({ studentNo: row.studentNo, fullName: row.fullName })} />
                    </span>
                  </td>
                  {(!isOpen || isMixed) && (
                    <>
                      <td className="text-center">{row.booklet ?? "—"}</td>
                      <td className="whitespace-nowrap text-center tabular-nums">
                        {!row.hasOptical && isMixed ? "—" : <><span className="text-emerald-600">{row.correct}</span><span className="text-stone-300"> / </span><span className="text-red-500">{row.wrong}</span><span className="text-stone-300"> / </span><span className="text-stone-500">{row.blank}</span></>}
                      </td>
                      {isMixed && <td className="text-center tabular-nums">{row.hasOptical ? fmt(row.mcScore ?? 0) : "—"}</td>}
                    </>
                  )}
                  {isOpen && (
                    qs.map((x, i) => {
                      const n = parseNum(x);
                      const bad = n !== null && (n < 0 || n > d.questionPoints[i]);
                      return (
                        <td key={i} className="px-1 text-center" onClick={(e) => e.stopPropagation()}>
                          <input className={`input w-14 px-1.5 text-center ${bad ? "border-red-400 bg-red-50" : ""}`} value={x} placeholder={absent ? "G" : ""} inputMode="decimal"
                            onChange={(e) => setDr((p) => ({ ...p, q: { ...p.q, [row.resultId]: (p.q[row.resultId] ?? []).map((y, j) => (j === i ? e.target.value : y)) } }))} />
                        </td>
                      );
                    })
                  )}
                  <td className="text-right tabular-nums">{absent ? <AbsentMark /> : fmt(raw)}</td>
                  <td className="text-center" onClick={(e) => e.stopPropagation()}>
                    <BonusInput value={totalBonus} disabled={absent} onChange={(v) => setRowTotalBonus(row.resultId, v)} />
                  </td>
                  {activeProjects.map((p) => (
                    <td key={p.id} className="text-center tabular-nums">{absent ? "—" : fmt(row.projectScores[p.id] ?? null)}</td>
                  ))}
                  <td className="text-right text-[15px] font-semibold tabular-nums text-stone-900">{final === null ? <AbsentMark /> : fmt(final)}</td>
                </tr>
              );
            })}
            {sorted.length === 0 && (
              <tr><td colSpan={20} className="py-10 text-center text-stone-500">Aramaya uyan öğrenci yok.</td></tr>
            )}
          </tbody>
        </table>
      </div>

      {/* Özet istatistikler */}
      <div className="mt-5">
        <h3 className="mb-3 text-sm font-semibold text-stone-900">Özet istatistikler</h3>
        <div className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-6">
          <StatTile label="Sınava giren" value={present.length} sub={`/${d.rows.length}`} />
          <StatTile label="Ortalama" value={fmt(st.mean)} />
          <StatTile label="Medyan" value={fmt(st.median)} />
          <StatTile label="Std. sapma" value={fmt(st.std)} />
          <StatTile label="En yüksek" value={fmt(st.max)} />
          <StatTile label="En düşük" value={fmt(st.min)} />
        </div>
      </div>

      <div className="mt-4"><ErrorText error={save.error} /></div>
      {reasonModal}
      <GradeHistoryModal examId={exam.id} student={historyOf} onClose={() => setHistoryOf(null)} allowUndo />
      <StepFooter onBack={onBack}>
        <button className="btn-primary" disabled={save.isPending || invalidQ} onClick={() => save.mutate()}>Kaydet ve İlerle →</button>
      </StepFooter>
    </div>
  );
}

const AbsentMark = () => (
  <span title="Sınava girmedi" className="inline-flex h-6 min-w-6 items-center justify-center rounded-md bg-stone-100 px-1.5 text-xs font-semibold text-stone-500">G</span>
);

/** Bonus kutusu: ortalı; sadece kutu seçiliyken fare tekerleğiyle artırıp azaltılır. */
function BonusInput({ value, disabled, onChange }: { value: number; disabled?: boolean; onChange: (v: number) => void }) {
  const ref = useRef<HTMLInputElement>(null);
  const [text, setText] = useState(value ? String(value) : "");
  const focused = useRef(false);

  useEffect(() => {
    if (!focused.current) setText(value ? String(value) : "");
  }, [value]);

  useEffect(() => {
    const el = ref.current;
    if (!el) return;
    const onWheel = (e: WheelEvent) => {
      if (document.activeElement !== el) return; // seçili değilse sayfa normal kayar
      e.preventDefault();
      const next = Math.round(((parseNum(el.value) ?? 0) + (e.deltaY < 0 ? 1 : -1)) * 100) / 100;
      setText(next ? String(next) : "");
      onChange(next);
    };
    el.addEventListener("wheel", onWheel, { passive: false });
    return () => el.removeEventListener("wheel", onWheel);
  }, [onChange]);

  return (
    <input
      ref={ref}
      value={text}
      disabled={disabled}
      inputMode="decimal"
      placeholder="0"
      title="Seçiliyken fare tekerleğiyle artırıp azaltabilirsiniz"
      onFocus={() => (focused.current = true)}
      onBlur={() => { focused.current = false; setText(value ? String(value) : ""); }}
      onChange={(e) => {
        setText(e.target.value);
        const n = parseNum(e.target.value);
        if (e.target.value.trim() === "") onChange(0);
        else if (n !== null) onChange(n);
      }}
      className={`h-8 w-16 rounded-lg border bg-white text-center text-sm tabular-nums shadow-sm outline-none transition focus:border-orange-400 focus:ring-4 focus:ring-orange-500/10 disabled:bg-stone-50 disabled:text-stone-300 ${
        value > 0 ? "border-emerald-200 text-emerald-700" : value < 0 ? "border-red-200 text-red-600" : "border-stone-200 text-stone-700"
      }`}
    />
  );
}

// ================================================================ Proje notları

/** Aç-kapa düğmesi: açıkken (turuncu) projeler sınava yansır; kapatınca devre dışı kalır ama silinmez. */
type ReasonFn = (message?: import("react").ReactNode) => Promise<string | null>;

function ProjectToggle({ examId, projects, open, setOpen, getReason }: {
  examId: number; projects: ExamProject[]; open: boolean; setOpen: (v: boolean) => void; getReason?: ReasonFn;
}) {
  const qc = useQueryClient();
  const toast = useToast();
  const active = projects.filter((p) => p.isActive);
  const [busy, setBusy] = useState(false);

  const setAll = async (isActive: boolean) => {
    let reason: string | null = null;
    if (getReason) {
      reason = await getReason("Proje notlarının açılıp kapatılması nihai puanları değiştirir.");
      if (reason === null) return;
    }
    setBusy(true);
    try {
      for (const p of projects.filter((x) => x.isActive !== isActive))
        await api.put(`/exams/${examId}/projects/${p.id}`, { name: p.name, mode: p.mode, weight: p.weight, isActive, reason });
      await qc.invalidateQueries({ queryKey: ["grades", examId] });
    } catch (e) {
      toast.error(errorText(e));
    } finally {
      setBusy(false);
    }
  };

  const click = async () => {
    if (open) {
      setOpen(false);
      if (active.length > 0) {
        await setAll(false);
        toast.info("Proje notları devre dışı bırakıldı. Girdiğiniz değerler saklanıyor; tekrar açınca geri gelir.");
      }
    } else {
      setOpen(true);
      if (projects.length > 0 && active.length === 0) {
        await setAll(true);
        toast.success("Proje notları yeniden etkinleştirildi.");
      }
    }
  };

  return (
    <button type="button" onClick={click} disabled={busy}
      className={open ? "btn border border-orange-500 bg-orange-500 text-white hover:bg-orange-600" : "btn-outline"}>
      <svg viewBox="0 0 20 20" fill="currentColor" className="h-4 w-4"><path fillRule="evenodd" clipRule="evenodd" d="M4.5 2A1.5 1.5 0 0 0 3 3.5v13A1.5 1.5 0 0 0 4.5 18h11a1.5 1.5 0 0 0 1.5-1.5V7.62a1.5 1.5 0 0 0-.44-1.06l-4.12-4.12A1.5 1.5 0 0 0 11.38 2H4.5Zm2.25 8.5a.75.75 0 0 0 0 1.5h6.5a.75.75 0 0 0 0-1.5h-6.5Zm0 3a.75.75 0 0 0 0 1.5h6.5a.75.75 0 0 0 0-1.5h-6.5Z" /></svg>
      {active.length > 0 ? `Proje notu · ${active.length}` : "Proje notu ekle"}
    </button>
  );
}

const MODES: { value: ProjectMode; title: string; text: string }[] = [
  { value: "AddOnTop", title: "Sınav puanının üzerine ekle", text: "Proje notu, etkisi kadar puana çevrilip sınav puanına eklenir." },
  { value: "Include", title: "Sınav puanına dahil et", text: "Proje, sınav puanının etkisi kadar kısmının yerine geçer." },
];

function ProjectsPanel({ examId, projects, onEmptyClose, getReason }: { examId: number; projects: ExamProject[]; onEmptyClose: () => void; getReason?: ReasonFn }) {
  const [adding, setAdding] = useState(projects.length === 0);
  useEffect(() => {
    if (projects.length === 0) setAdding(true);
  }, [projects.length]);

  return (
    <div className="mt-4 rounded-2xl border border-orange-200 bg-orange-50/40 p-4 sm:p-5">
      {projects.length > 0 && (
        <div className="space-y-2">
          {projects.map((p) => <ProjectRow key={p.id} examId={examId} p={p} getReason={getReason} />)}
        </div>
      )}

      {adding ? (
        <AddProjectForm examId={examId} getReason={getReason} nextName={`Proje ${projects.length + 1}`}
          onCancel={projects.length === 0 ? onEmptyClose : () => setAdding(false)}
          onAdded={() => setAdding(false)} />
      ) : (
        <button className="mt-3 text-sm font-medium text-orange-700 hover:text-orange-800" onClick={() => setAdding(true)}>
          + Başka bir proje notu ekle
        </button>
      )}
    </div>
  );
}

function ProjectRow({ examId, p, getReason }: { examId: number; p: ExamProject; getReason?: ReasonFn }) {
  const qc = useQueryClient();
  const toast = useToast();
  const confirm = useConfirm();
  const [name, setName] = useState(p.name);
  const [weight, setWeight] = useState(String(p.weight));

  const update = async (patch: Partial<ExamProject>) => {
    try {
      let reason: string | null = null;
      if (getReason) {
        reason = await getReason(`"${p.name}" proje notu değiştiriliyor.`);
        if (reason === null) { setWeight(String(p.weight)); setName(p.name); return; }
      }
      await api.put(`/exams/${examId}/projects/${p.id}`, { name: p.name, mode: p.mode, weight: p.weight, isActive: p.isActive, ...patch, reason });
      await qc.invalidateQueries({ queryKey: ["grades", examId] });
    } catch (e) {
      toast.error(errorText(e));
      setWeight(String(p.weight));
      setName(p.name);
    }
  };

  const remove = async () => {
    const ok = await confirm({ title: "Proje notu silinsin mi?", message: `"${p.name}" ve yüklenen notları silinecek.`, confirmText: "Sil", tone: "danger" });
    if (!ok) return;
    try {
      let reason = "";
      if (getReason) {
        const r = await getReason(`"${p.name}" proje notu siliniyor.`);
        if (r === null) return;
        reason = r;
      }
      await api.del(`/exams/${examId}/projects/${p.id}${reason ? `?reason=${encodeURIComponent(reason)}` : ""}`);
      await qc.invalidateQueries({ queryKey: ["grades", examId] });
      toast.success(`"${p.name}" silindi.`);
    } catch (e) {
      toast.error(errorText(e));
    }
  };

  return (
    <div className={`flex flex-wrap items-center gap-3 rounded-xl border bg-white px-3 py-2.5 ${p.isActive ? "border-stone-200" : "border-dashed border-stone-300 opacity-70"}`}>
      <label className="relative inline-flex cursor-pointer items-center" title={p.isActive ? "Sınava yansıyor" : "Devre dışı"}>
        <input type="checkbox" className="peer sr-only" checked={p.isActive} onChange={(e) => update({ isActive: e.target.checked })} />
        <span className="h-5 w-9 rounded-full bg-stone-300 transition peer-checked:bg-orange-500" />
        <span className="absolute left-0.5 top-0.5 h-4 w-4 rounded-full bg-white shadow transition peer-checked:translate-x-4" />
      </label>
      <span className="rounded-full bg-stone-100 px-2 py-0.5 text-[11px] font-medium text-stone-600">{examTypeLabel[p.kind ?? "Proje"]}</span>
      <input className="input h-9 w-36 font-medium" value={name} onChange={(e) => setName(e.target.value)}
        onBlur={() => name.trim() && name !== p.name && update({ name: name.trim() })} aria-label="Proje adı" />
      <div className="inline-flex rounded-lg border border-stone-200 bg-stone-50 p-0.5 text-xs">
        {MODES.map((m) => (
          <button key={m.value} type="button" title={m.text} onClick={() => m.value !== p.mode && update({ mode: m.value })}
            className={`rounded-md px-2.5 py-1.5 font-medium transition ${p.mode === m.value ? "bg-white text-stone-900 shadow-sm" : "text-stone-500 hover:text-stone-800"}`}>
            {m.value === "AddOnTop" ? "Üzerine ekle" : "Sınava dahil"}
          </button>
        ))}
      </div>
      <div className="flex items-center gap-1.5 text-sm text-stone-500">
        Etkisi
        <input className="input h-9 w-16 text-center" value={weight} inputMode="decimal" onChange={(e) => setWeight(e.target.value)}
          onBlur={() => { const w = parseNum(weight); if (w !== null && w !== p.weight) update({ weight: w }); }} aria-label="Etki" />
        puan
      </div>
      <span className="text-xs text-stone-400">{p.scoreCount} öğrenci</span>
      <button className="ml-auto rounded-lg p-1.5 text-stone-400 hover:bg-red-50 hover:text-red-600" onClick={remove} aria-label="Sil" title="Sil">
        <svg viewBox="0 0 20 20" fill="currentColor" className="h-4 w-4"><path fillRule="evenodd" clipRule="evenodd" d="M8.75 1A2.75 2.75 0 0 0 6 3.75v.44c-.8.08-1.58.18-2.36.3a.75.75 0 1 0 .22 1.49l.15-.02.83 10.4A2.75 2.75 0 0 0 7.58 19h4.84a2.75 2.75 0 0 0 2.74-2.53l.84-10.4.15.02a.75.75 0 1 0 .22-1.49A41 41 0 0 0 14 4.19v-.44A2.75 2.75 0 0 0 11.25 1h-2.5ZM10 4c.84 0 1.67.03 2.5.08v-.33c0-.69-.56-1.25-1.25-1.25h-2.5c-.69 0-1.25.56-1.25 1.25v.33C8.33 4.03 9.16 4 10 4Z" /></svg>
      </button>
    </div>
  );
}

function AddProjectForm({ examId, nextName, onCancel, onAdded, getReason }: { examId: number; nextName: string; onCancel: () => void; onAdded: () => void; getReason?: ReasonFn }) {
  const qc = useQueryClient();
  const toast = useToast();
  const [file, setFile] = useState<File | null>(null);
  const [name, setName] = useState(nextName);
  const [kind, setKind] = useState<ExamType>("Proje");
  const [mode, setMode] = useState<ProjectMode>("AddOnTop");
  const [weight, setWeight] = useState("30");
  const w = parseNum(weight) ?? 0;

  const add = useMutation({
    mutationFn: async () => {
      const fd = new FormData();
      if (getReason) {
        const reason = await getReason("Yeni proje notu eklenmesi nihai puanları değiştirir.");
        if (reason === null) throw new Error("Ekleme iptal edildi.");
        fd.append("reason", reason);
      }
      fd.append("file", file!);
      fd.append("name", name.trim());
      fd.append("kind", kind);
      fd.append("mode", mode);
      fd.append("weight", String(w));
      return api.post<{ matched: number; unmatched: string[] }>(`/exams/${examId}/projects`, fd);
    },
    onSuccess: async (r) => {
      await qc.invalidateQueries({ queryKey: ["grades", examId] });
      toast.success(`${r.matched} öğrencinin ${examTypeLabel[kind].toLocaleLowerCase("tr")} notu eklendi.`);
      if (r.unmatched.length > 0) toast.warning(`Sınıf listesinde bulunamayan ${r.unmatched.length} satır atlandı: ${r.unmatched.slice(0, 3).join(", ")}${r.unmatched.length > 3 ? "…" : ""}`, 6000);
      onAdded();
    },
    onError: (e) => toast.error(errorText(e)),
  });

  return (
    <div className="mt-3 rounded-xl border border-stone-200 bg-white p-4">
      <div className="mb-4 inline-flex flex-wrap rounded-lg border border-stone-200 bg-stone-50 p-0.5">
        {COMPONENT_TYPES.map((t) => (
          <button key={t} type="button" onClick={() => setKind(t)}
            className={`rounded-md px-4 py-1.5 text-sm font-medium ${kind === t ? "bg-brand-gold text-white shadow-sm" : "text-stone-600"}`}>{examTypeLabel[t]}</button>
        ))}
      </div>
      <div className="grid gap-4 lg:grid-cols-[minmax(0,1.1fr)_minmax(0,1fr)]">
        <FileDrop key={kind} label={`${examTypeLabel[kind]} notları`} accept=".xlsx" file={file} onFile={setFile} hint={`Sütunlar: Öğrenci No · Ad Soyad · ${examTypeLabel[kind]} Notu (100 üzerinden)`} />
        <div className="grid grid-cols-[1fr_auto] gap-3">
          <div>
            <label className="label">Ad</label>
            <input className="input" value={name} onChange={(e) => setName(e.target.value)} />
          </div>
          <div>
            <label className="label">Etkisi</label>
            <div className="relative">
              <input className="input w-24 pr-11 text-center" value={weight} onChange={(e) => setWeight(e.target.value)} inputMode="decimal" />
              <span className="pointer-events-none absolute right-3 top-1/2 -translate-y-1/2 text-xs text-stone-400">puan</span>
            </div>
          </div>
        </div>
      </div>
      <div className="mt-4 grid gap-2 sm:grid-cols-2">
        {MODES.map((m) => (
          <button key={m.value} type="button" onClick={() => setMode(m.value)}
            className={`rounded-xl border-2 px-4 py-3 text-left transition ${mode === m.value ? "border-orange-500 bg-orange-50" : "border-stone-200 hover:border-stone-300"}`}>
            <div className="text-sm font-semibold text-stone-900">{m.title}</div>
            <div className="mt-0.5 text-xs text-stone-500">{m.text}</div>
          </button>
        ))}
      </div>
      <div className="mt-4 flex justify-end gap-2">
        <button className="btn-outline" onClick={onCancel}>Vazgeç</button>
        <button className="btn-primary" disabled={!file || !name.trim() || w <= 0 || w > 100 || add.isPending} onClick={() => add.mutate()}>
          {add.isPending ? "Ekleniyor…" : "Notları ekle"}
        </button>
      </div>
    </div>
  );
}
