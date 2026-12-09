import { useCallback, useEffect, useRef, useState, type ReactNode } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { GradeRange, GradingData, GradingScheme, MakeupRule, Semester } from "../../api/types";
import type { RuleVersion } from "../../api/sinavTypes";
import { Alert, ErrorText, Modal, Spinner, Tooltip } from "../../components/ui";
import { parseNum, semesterLabel } from "../../lib/labels";

// ------------------------------------------------------------------ [SINAV] yürürlük dönemi
export interface Period { effectiveYear: string; effectiveSemester: Semester }

function currentPeriod(): Period {
  const now = new Date();
  const m = now.getMonth() + 1;
  const start = m >= 9 ? now.getFullYear() : now.getFullYear() - 1;
  return { effectiveYear: `${start}-${start + 1}`, effectiveSemester: m >= 9 || m === 1 ? "Guz" : m <= 6 ? "Bahar" : "Yaz" };
}

/**
 * Kural değişikliği kaydedilirken hangi dönemden itibaren geçerli olacağını sorar.
 * Eski dönemler kendi yürürlükteki sürümüyle hesaplanır; sürümler silinmez.
 * `const [askPeriod, periodModal] = useEffectivePeriod();` → `await askPeriod("açıklama")` = Period | null.
 */
function useEffectivePeriod(): [(what: string) => Promise<Period | null>, ReactNode] {
  const [state, setState] = useState<{ what: string } | null>(null);
  const [p, setP] = useState<Period>(currentPeriod);
  const resolver = useRef<((v: Period | null) => void) | null>(null);
  const ask = useCallback((what: string) => new Promise<Period | null>((resolve) => {
    resolver.current = resolve;
    setP(currentPeriod());
    setState({ what });
  }), []);
  const finish = (v: Period | null) => {
    resolver.current?.(v);
    resolver.current = null;
    setState(null);
  };
  const start = Number(currentPeriod().effectiveYear.slice(0, 4));
  const years = Array.from({ length: 8 }, (_, i) => `${start + 2 - i}-${start + 3 - i}`);
  const modal = (
    <Modal open={state !== null} title="Hangi dönemden itibaren geçerli?" onClose={() => finish(null)}
      footer={
        <>
          <button className="btn-outline" onClick={() => finish(null)}>Vazgeç</button>
          <button className="btn-primary" onClick={() => finish(p)}>Kaydet</button>
        </>
      }>
      <div className="space-y-3">
        <p className="text-sm text-stone-600">
          {state?.what} seçtiğiniz dönemden itibaren geçerli olur. Daha önceki dönemlerin dersleri kendi dönemlerindeki kurala göre hesaplanmaya devam eder;
          kesinleştirilmiş dersler ise hiç etkilenmez. Eski sürümler silinmez.
        </p>
        <div className="grid grid-cols-2 gap-3">
          <div>
            <label className="label">Akademik yıl</label>
            <select className="input" value={p.effectiveYear} onChange={(e) => setP({ ...p, effectiveYear: e.target.value })}>
              {years.map((y) => <option key={y} value={y}>{y}</option>)}
            </select>
          </div>
          <div>
            <label className="label">Dönem</label>
            <select className="input" value={p.effectiveSemester} onChange={(e) => setP({ ...p, effectiveSemester: e.target.value as Semester })}>
              {(["Guz", "Bahar", "Yaz"] as Semester[]).map((x) => <option key={x} value={x}>{semesterLabel[x]}</option>)}
            </select>
          </div>
        </div>
      </div>
    </Modal>
  );
  return [ask, modal];
}

const kindLabel: Record<RuleVersion["kind"], string> = { Weights: "Ağırlıklar", GradeScale: "Harf aralıkları", MakeupRule: "Bütünleme kuralı" };

function describeVersion(v: RuleVersion): string {
  try {
    const j = JSON.parse(v.jsonValue);
    if (v.kind === "Weights") return Object.entries(j as Record<string, number>).map(([k, w]) => `${k} %${w}`).join(" + ");
    if (v.kind === "MakeupRule") return j === "HigherOfBoth" || j?.rule === "HigherOfBoth" ? "Yüksek olan alınır" : "Bütünleme esas alınır";
    if (v.kind === "GradeScale") {
      const arr = (Array.isArray(j) ? j : j.ranges ?? []) as { letter?: string; Letter?: string }[];
      return arr.map((r) => r.letter ?? r.Letter).filter(Boolean).join(", ");
    }
  } catch { /* ham değer gösterilir */ }
  return v.jsonValue.length > 80 ? `${v.jsonValue.slice(0, 80)}…` : v.jsonValue;
}

/** Notlandırma yönetmeliği: ağırlıklar, bütünleme kuralı, harf notu şemaları. */
export default function GradingTab() {
  const qc = useQueryClient();
  const data = useQuery({ queryKey: ["grading"], queryFn: () => api.get<GradingData>("/admin/grading") });
  const [mid, setMid] = useState("40");
  const [fin, setFin] = useState("60");
  const [rule, setRule] = useState<MakeupRule>("MakeupReplacesFinal");
  const [saved, setSaved] = useState(false);
  const [editing, setEditing] = useState<GradingScheme | "new" | null>(null);
  const [askPeriod, periodModal] = useEffectivePeriod();
  const versions = useQuery({ queryKey: ["rule-versions"], queryFn: () => api.get<RuleVersion[]>("/admin/rule-versions") });

  useEffect(() => {
    if (!data.data) return;
    setMid(String(data.data.midtermWeight));
    setFin(String(data.data.finalWeight));
    setRule(data.data.makeupRule);
  }, [data.data]);

  const refresh = () => { qc.invalidateQueries({ queryKey: ["grading"] }); qc.invalidateQueries({ queryKey: ["rule-versions"] }); };
  const m = parseNum(mid) ?? 0;
  const f = parseNum(fin) ?? 0;
  const sumOk = Math.abs(m + f - 100) < 0.001;

  const saveWeights = useMutation({
    mutationFn: async () => {
      const period = await askPeriod("Yeni ağırlıklar ve bütünleme kuralı");
      if (!period) throw new Error("Kaydetme iptal edildi.");
      return api.put("/admin/grading/weights", { midtermWeight: m, finalWeight: f, makeupRule: rule, ...period });
    },
    onSuccess: () => { setSaved(true); refresh(); },
  });
  const activate = useMutation({
    mutationFn: async (id: number) => {
      const period = await askPeriod("Seçtiğiniz harf notu şeması");
      if (!period) throw new Error("İşlem iptal edildi.");
      return api.post(`/admin/grading/schemes/${id}/activate`, period);
    },
    onSuccess: refresh,
  });
  const remove = useMutation({ mutationFn: (id: number) => api.del(`/admin/grading/schemes/${id}`), onSuccess: refresh });

  if (data.isLoading) return <Spinner />;
  if (data.error) return <ErrorText error={data.error} />;

  return (
    <div className="space-y-6">
      <section data-tour="not-agirlik" className="card p-6">
        <h2>Sınav ağırlıkları</h2>
        <p className="mt-1 text-sm text-stone-600">Dönem sonu puanı = Vize × ağırlık + Final × ağırlık. Toplam 100 olmalıdır.</p>
        <div className="mt-4 grid max-w-2xl grid-cols-3 gap-4">
          <div>
            <label className="label">Vize (%)</label>
            <input className="input" value={mid} onChange={(e) => { setMid(e.target.value); setSaved(false); }} inputMode="decimal" />
          </div>
          <div>
            <label className="label">Final (%)</label>
            <input className="input" value={fin} onChange={(e) => { setFin(e.target.value); setSaved(false); }} inputMode="decimal" />
          </div>
          <div>
            <label className="label">Bütünleme (%)</label>
            <input className="input bg-stone-100 text-stone-500" value={fin} readOnly disabled title="Bütünleme, finalin yerine geçer ve aynı ağırlığı taşır" />
          </div>
        </div>
        <p className={`mt-2 text-sm ${sumOk ? "text-emerald-700" : "text-red-600"}`}>
          Toplam: %{m + f} {sumOk ? "✓" : "— toplam 100 olmalıdır"}
        </p>

        <div className="mt-5">
          <label className="label">Bütünleme kuralı</label>
          <p className="mb-2 text-xs text-stone-500">Bütünleme finalin yerine geçer ve finalle aynı ağırlığı taşır.</p>
          <div className="grid max-w-2xl gap-3 sm:grid-cols-2">
            {([
              ["MakeupReplacesFinal", "Bütünleme esas alınır", "Bütünlemeye giren öğrencinin bütünleme notu, final notu yüksek olsa bile finalin yerine geçer."],
              ["HigherOfBoth", "Yüksek olan alınır", "Final ve bütünlemeden öğrencinin lehine olan (yüksek) not kullanılır."],
            ] as [MakeupRule, string, string][]).map(([v, t, d]) => (
              <button key={v} type="button" onClick={() => { setRule(v); setSaved(false); }}
                className={`rounded-xl border-2 p-3 text-left ${rule === v ? "border-brand-goldDark bg-brand-goldSoft" : "border-stone-200"}`}>
                <div className="font-semibold text-brand-dark">{t}{v === "MakeupReplacesFinal" && <span className="ml-1 text-xs font-normal text-stone-500">(varsayılan)</span>}</div>
                <div className="mt-1 text-sm text-stone-600">{d}</div>
              </button>
            ))}
          </div>
        </div>

        <div className="mt-5 flex items-center gap-3">
          <button className="btn-primary" disabled={!sumOk || saveWeights.isPending} onClick={() => saveWeights.mutate()}>Kaydet</button>
          {saved && <span className="text-sm text-emerald-700">✓ Kaydedildi</span>}
        </div>
        <div className="mt-3"><ErrorText error={saveWeights.error} /></div>
      </section>

      <section data-tour="not-sema" className="card p-6">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div>
            <h2>Notlandırma şemaları</h2>
            <p className="mt-1 text-sm text-stone-600">Seçili şema, dönem puanını harf notuna çevirmek için kullanılır. Açıklamayı görmek için harfin üzerine gelin.</p>
          </div>
          <button className="btn-gold" onClick={() => setEditing("new")}>+ Yeni şema</button>
        </div>
        <div className="mt-3"><ErrorText error={activate.error || remove.error} /></div>

        <div className="mt-4 grid gap-4 lg:grid-cols-2">
          {data.data!.schemes.map((s) => (
            <div key={s.id} className={`rounded-xl border-2 p-4 ${s.isActive ? "border-brand-gold bg-brand-goldSoft/40" : "border-stone-200"}`}>
              <div className="flex items-start justify-between gap-2">
                <div className="font-semibold text-brand-dark">{s.name}</div>
                {s.isActive ? <span className="badge bg-brand-gold text-brand-dark">Seçili</span> : (
                  <button className="btn-outline btn-sm" onClick={() => activate.mutate(s.id)}>Bu şemayı kullan</button>
                )}
              </div>
              <div className="mt-3 flex flex-wrap gap-1.5">
                {s.ranges.map((r) => (
                  <Tooltip key={r.letter} text={`${r.letter} = ${r.min}–${r.max} ${r.description} (katsayı ${r.coefficient})`}>
                    <span className="rounded-md border border-stone-200 bg-white px-2 py-1 text-center">
                      <span className="block font-mono text-sm font-semibold">{r.letter}</span>
                      <span className="block text-[11px] text-stone-500">{r.min}–{r.max}</span>
                    </span>
                  </Tooltip>
                ))}
              </div>
              <div className="mt-3 flex gap-2">
                <button className="btn-outline btn-sm" onClick={() => setEditing(s)}>Düzenle</button>
                {!s.isActive && <button className="btn-danger btn-sm" onClick={() => remove.mutate(s.id)}>Sil</button>}
              </div>
            </div>
          ))}
        </div>
      </section>

      {/* [SINAV] Kural sürümleri: eski sürümler silinmez, arşivdeki dönemler kendi sürümüyle hesaplanır */}
      <section data-tour="not-surum" className="card p-6">
        <h2>Kural sürümleri</h2>
        <p className="mt-1 text-sm text-stone-600">
          Ağırlık, harf aralığı ve bütünleme kuralı değişiklikleri yürürlük dönemiyle birlikte saklanır. Bir ders, kendi dönemindeki sürümle hesaplanır;
          kesinleştirilmiş dersler hiç etkilenmez.
        </p>
        {versions.isLoading && <div className="mt-3"><Spinner /></div>}
        <ErrorText error={versions.error} />
        {versions.data && (
          <div className="table-wrap mt-3">
            <table className="table">
              <thead><tr><th>Tür</th><th>Değer</th><th>Geçerli dönem</th><th>Kaydeden</th><th>Kayıt tarihi</th></tr></thead>
              <tbody>
                {[...versions.data].sort((a, b) => b.id - a.id).map((v) => (
                  <tr key={v.id}>
                    <td className="whitespace-nowrap">{kindLabel[v.kind]}</td>
                    <td className="text-sm text-stone-600">{describeVersion(v)}</td>
                    <td className="whitespace-nowrap">{v.effectiveYear} {semesterLabel[v.effectiveSemester]}</td>
                    <td className="text-sm">{v.createdBy || "—"}</td>
                    <td className="whitespace-nowrap text-xs text-stone-500">{new Date(v.createdAt).toLocaleString("tr-TR")}</td>
                  </tr>
                ))}
                {versions.data.length === 0 && <tr><td colSpan={5} className="py-6 text-center text-sm text-stone-500">Henüz sürüm yok.</td></tr>}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {periodModal}
      {editing && (
        <SchemeModal scheme={editing === "new" ? null : editing} onClose={() => setEditing(null)} onSaved={refresh} askPeriod={askPeriod} />
      )}
    </div>
  );
}

interface RangeRow { letter: string; min: string; max: string; description: string; coefficient: string }

function SchemeModal({ scheme, onClose, onSaved, askPeriod }: {
  scheme: GradingScheme | null; onClose: () => void; onSaved: () => void; askPeriod: (what: string) => Promise<Period | null>;
}) {
  const initial: GradeRange[] = scheme?.ranges ?? [
    { letter: "AA", min: 90, max: 100, description: "", coefficient: 4 },
    { letter: "FF", min: 0, max: 89, description: "", coefficient: 0 },
  ];
  const [name, setName] = useState(scheme?.name ?? "");
  const [rows, setRows] = useState<RangeRow[]>(initial.map((r) => ({
    letter: r.letter, min: String(r.min), max: String(r.max), description: r.description, coefficient: String(r.coefficient),
  })));

  const parsed = rows.map((r) => ({
    letter: r.letter.trim().toUpperCase(), min: Number(r.min), max: Number(r.max), description: r.description, coefficient: parseNum(r.coefficient) ?? 0,
  }));
  const problem = validate(parsed);

  const save = useMutation({
    mutationFn: async () => {
      if (!scheme) return api.post("/admin/grading/schemes", { name, ranges: parsed });
      // Yalnızca kullanımdaki (seçili) şemanın değişikliği yeni bir kural sürümü oluşturur
      let period: Period | null | undefined;
      if (scheme.isActive) {
        period = await askPeriod("Düzenlenen harf aralıkları");
        if (!period) throw new Error("Kaydetme iptal edildi.");
      }
      return api.put(`/admin/grading/schemes/${scheme.id}`, { name, ranges: parsed, ...(period ?? {}) });
    },
    onSuccess: () => { onSaved(); onClose(); },
  });

  const update = (i: number, patch: Partial<RangeRow>) => setRows((rs) => rs.map((r, j) => (j === i ? { ...r, ...patch } : r)));

  return (
    <Modal open title={scheme ? "Şemayı düzenle" : "Yeni notlandırma şeması"} onClose={onClose} wide
      footer={
        <>
          <button className="btn-outline" onClick={onClose}>Vazgeç</button>
          <button className="btn-primary" disabled={!name.trim() || !!problem || save.isPending} onClick={() => save.mutate()}>Kaydet</button>
        </>
      }>
      <div className="space-y-4">
        <div>
          <label className="label">Şema adı</label>
          <input className="input" value={name} onChange={(e) => setName(e.target.value)} />
        </div>
        <table className="table">
          <thead>
            <tr><th>Harf</th><th>Alt</th><th>Üst</th><th>Açıklama</th><th>Katsayı</th><th /></tr>
          </thead>
          <tbody>
            {rows.map((r, i) => (
              <tr key={i}>
                <td><input className="input w-16 font-mono uppercase" value={r.letter} onChange={(e) => update(i, { letter: e.target.value })} /></td>
                <td><input className="input w-16" type="number" value={r.min} onChange={(e) => update(i, { min: e.target.value })} /></td>
                <td><input className="input w-16" type="number" value={r.max} onChange={(e) => update(i, { max: e.target.value })} /></td>
                <td><input className="input" value={r.description} onChange={(e) => update(i, { description: e.target.value })} /></td>
                <td><input className="input w-16" value={r.coefficient} onChange={(e) => update(i, { coefficient: e.target.value })} /></td>
                <td><button className="text-red-600 hover:underline" onClick={() => setRows((rs) => rs.filter((_, j) => j !== i))} disabled={rows.length <= 1}>Sil</button></td>
              </tr>
            ))}
          </tbody>
        </table>
        <button className="btn-outline btn-sm" onClick={() => setRows((rs) => [...rs, { letter: "", min: "", max: "", description: "", coefficient: "0" }])}>
          + Aralık ekle
        </button>
        {problem ? <Alert kind="warning">{problem}</Alert> : <Alert kind="success">Aralıklar 0–100'ü boşluksuz ve çakışmasız kapsıyor.</Alert>}
        <ErrorText error={save.error} />
      </div>
    </Modal>
  );
}

/** Sunucudaki kuralın aynısı: 0–100 boşluksuz, çakışmasız. */
function validate(ranges: { letter: string; min: number; max: number }[]): string | null {
  if (ranges.some((r) => !r.letter)) return "Her aralığın bir harfi olmalıdır.";
  if (new Set(ranges.map((r) => r.letter)).size !== ranges.length) return "Aynı harf birden fazla kez kullanılamaz.";
  if (ranges.some((r) => !Number.isInteger(r.min) || !Number.isInteger(r.max))) return "Sınırlar tam sayı olmalıdır.";
  if (ranges.some((r) => r.min > r.max)) return "Bir aralığın alt sınırı üst sınırından büyük olamaz.";
  const s = [...ranges].sort((a, b) => a.min - b.min);
  if (s[0].min !== 0) return "Aralıklar 0'dan başlamalıdır.";
  if (s[s.length - 1].max !== 100) return "Aralıklar 100'de bitmelidir.";
  for (let i = 1; i < s.length; i++) {
    if (s[i].min <= s[i - 1].max) return `${s[i - 1].letter} ve ${s[i].letter} aralıkları çakışıyor.`;
    if (s[i].min !== s[i - 1].max + 1) return `${s[i - 1].letter} ile ${s[i].letter} arasında boşluk var (${s[i - 1].max + 1}–${s[i].min - 1}).`;
  }
  return null;
}
