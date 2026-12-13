// [RAPOR] Rapor sayfasına eklenen bölümler: sınıf analizi kutuları, harf dağılımı, madde analizi, örnek kâğıtlar, indirme menüsü.
import { useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { Bar, BarChart, CartesianGrid, Cell, ResponsiveContainer, Tooltip as ReTooltip, XAxis, YAxis } from "recharts";
import { api, download } from "../../api/client";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import type { BookletStats, Report, ReportStudent } from "../../api/types";
import type { ClassAnalysis, ItemStat, OpenDist } from "../../api/raporTypes";
import { errorText, useToast } from "../../components/feedback";
import { StatTile } from "../../components/ui";
import { examTypeLabel, fmt } from "../../lib/labels";

const BAR = "#60a5fa";
const LOW = "#dc2626";
const GRID = "#f1f0ef";

/** Madde analizi değerleri her zaman iki haneli (0,45) — sunucudaki ReportFormat.Fixed2 ile aynı. */
const fixed2 = (n: number | null | undefined) => (n === null || n === undefined ? "—" : n.toFixed(2).replace(".", ","));

// ------------------------------------------------------------------ sınıf analizi

/** Katılım oranı, geçme oranı ve geçme eşiği kutuları (mevcut özet kutularının altında). */
export function ClassSummaryTiles({ c }: { c: ClassAnalysis }) {
  return (
    <div className="grid grid-cols-2 gap-3 sm:grid-cols-3 print:grid-cols-3 print:gap-2">
      <StatTile label="Katılım oranı" value={`%${fmt(c.participationRate, 1)}`} sub={`${c.present}/${c.total}`}
        hint={c.absent > 0 ? `${c.absent} öğrenci sınava girmedi` : "Tüm öğrenciler girdi"} />
      <StatTile label="Geçme oranı" value={`%${fmt(c.passRate, 1)}`} sub={`${c.passCount} geçti / ${c.failCount} kaldı`}
        hint="Sınava girenler içinde" />
      <StatTile label="Geçme eşiği" value={c.passThreshold === null ? "—" : `≥ ${c.passThreshold}`}
        hint="Katsayısı 0'dan büyük en düşük harfin alt sınırı" />
    </div>
  );
}

/** Harf notu dağılımı (aktif harf aralıklarıyla, sınav nihai puanına göre) ve geçen/kalan başarı dağılımı. */
export function LetterDistribution({ c }: { c: ClassAnalysis }) {
  if (c.letters.length === 0) return null;
  const present = Math.max(c.present, 1);
  return (
    <div className="grid items-start gap-4 lg:grid-cols-[minmax(0,1.8fr)_minmax(0,1.2fr)]">
      <section className="card p-5">
        <h2>Harf notu dağılımı</h2>
        <p className="text-xs text-stone-500">
          Sınav puanına göre, yöneticinin aktif harf aralıklarıyla · <span style={{ color: LOW }}>■</span> kalan harfler
        </p>
        <div className="mt-3 h-52">
          <ResponsiveContainer width="100%" height="100%">
            <BarChart data={c.letters} margin={{ top: 16, right: 4, left: -24, bottom: 0 }}>
              <CartesianGrid vertical={false} stroke={GRID} />
              <XAxis dataKey="letter" tick={{ fontSize: 11, fill: "#78716c" }} axisLine={{ stroke: "#e7e5e4" }} tickLine={false} interval={0} />
              <YAxis allowDecimals={false} tick={{ fontSize: 11, fill: "#a8a29e" }} axisLine={false} tickLine={false} />
              <ReTooltip cursor={{ fill: "rgba(96,165,250,0.12)" }} contentStyle={{ borderRadius: 8, border: "1px solid #e7e5e4", fontSize: 12 }}
                formatter={(v: number, _n, p) => [`${v} öğrenci (%${fmt((p.payload as { rate: number }).rate, 1)})`, "Sayı"]}
                labelFormatter={(l, items) => {
                  const b = items?.[0]?.payload as { min: number; max: number } | undefined;
                  return b ? `${l} (${b.min}–${b.max})` : String(l);
                }} />
              <Bar dataKey="count" radius={[4, 4, 0, 0]} maxBarSize={40} isAnimationActive={false}
                label={{ position: "top", fontSize: 10, fill: "#78716c", formatter: (v: number) => (v ? v : "") }}>
                {c.letters.map((l) => <Cell key={l.letter} fill={l.passing ? BAR : LOW} />)}
              </Bar>
            </BarChart>
          </ResponsiveContainer>
        </div>
      </section>

      <section className="card p-5">
        <h2>Başarı dağılımı</h2>
        <p className="text-xs text-stone-500">Sınava girenlerin geçen / kalan dağılımı</p>
        <div className="mt-4 flex h-7 overflow-hidden rounded-lg bg-stone-100 text-xs font-semibold text-white">
          {c.passCount > 0 && <div className="flex items-center justify-center" style={{ width: `${(c.passCount / present) * 100}%`, background: BAR }}>{c.passCount}</div>}
          {c.failCount > 0 && <div className="flex items-center justify-center" style={{ width: `${(c.failCount / present) * 100}%`, background: LOW }}>{c.failCount}</div>}
        </div>
        <div className="mt-2 flex justify-between text-sm">
          <span><span style={{ color: BAR }}>■</span> Geçen <b className="tabular-nums">%{fmt(c.passRate, 1)}</b></span>
          <span><span style={{ color: LOW }}>■</span> Kalan <b className="tabular-nums">%{fmt(100 - c.passRate, 1)}</b></span>
        </div>
        <p className="mt-3 text-xs leading-relaxed text-stone-500">
          {c.passThreshold === null
            ? "Aktif harf aralıklarında katsayısı 0'dan büyük harf yok; geçme eşiği tanımlı değil."
            : <>Geçme eşiği <b>{c.passThreshold}</b>: aktif harf aralıklarında katsayısı 0'dan büyük en düşük harfin alt sınırı. Puan tam sayıya yuvarlanıp harf aralığıyla eşleştirilir (dönem sayfasındaki kuralla aynı).</>}
        </p>
      </section>
    </div>
  );
}

// ------------------------------------------------------------------ madde analizi tablosu

const pTone: Record<string, string> = {
  "Çok kolay": "bg-sky-50 text-sky-700", Kolay: "bg-sky-50 text-sky-700", Orta: "bg-stone-100 text-stone-600",
  Zor: "bg-amber-50 text-amber-700", "Çok zor": "bg-red-50 text-red-700",
};
const dTone: Record<string, string> = {
  "Çok iyi": "bg-emerald-50 text-emerald-700", İyi: "bg-emerald-50 text-emerald-700",
  Düzeltilmeli: "bg-amber-50 text-amber-700", Zayıf: "bg-red-50 text-red-700",
};

interface Row {
  no: number;
  correctAnswer: string;
  maxPoints: number;
  mean: number;
  correct: number;
  it?: ItemStat;
  dist?: OpenDist;
}
type SortKey = "no" | "max" | "mean" | "std" | "zero" | "partial" | "full" | "correct" | "wrong" | "blank" | "p" | "d" | "r";

const val = (r: Row, k: SortKey): number | null => {
  switch (k) {
    case "no": return r.no;
    case "max": return r.maxPoints;
    case "mean": return r.mean;
    case "std": return r.dist?.stdDev ?? null;
    case "zero": return r.dist?.zero ?? null;
    case "partial": return r.dist?.partial ?? null;
    case "full": return r.dist?.full ?? null;
    case "correct": return r.correct;
    case "wrong": return r.it?.wrongRate ?? null;
    case "blank": return r.it?.blankRate ?? null;
    case "p": return r.it?.p ?? null;
    case "d": return r.it?.d ?? null;
    case "r": return r.it?.rPbis ?? null;
  }
};

/** "Madde analizi": güçlük p, ayırt edicilik D, r_pbis. Sıralanabilir; seçili kitapçık / "Tümü" sekmesini izler. */
export function ItemAnalysisCard({ set, mc, isAll, missing, label }: {
  set: BookletStats; mc: boolean; isAll: boolean; missing: Set<number>; label: string | null;
}) {
  const [sort, setSort] = useState<{ key: SortKey; dir: 1 | -1 }>({ key: "no", dir: 1 });
  const items = useMemo(() => new Map((set.items ?? []).map((i) => [i.questionNo, i])), [set]);
  const dists = useMemo(() => new Map((set.openDist ?? []).map((d) => [d.questionNo, d])), [set]);
  const rows: Row[] = useMemo(() => set.questions.map((q) => ({
    no: q.questionNo, correctAnswer: q.correctAnswer, maxPoints: q.maxPoints, mean: q.averageScore,
    correct: items.get(q.questionNo)?.correctRate ?? q.correctRate, it: items.get(q.questionNo), dist: dists.get(q.questionNo),
  })), [set, items, dists]);

  const sorted = useMemo(() => [...rows].sort((a, b) => {
    const x = val(a, sort.key), y = val(b, sort.key);
    if (x === null && y === null) return a.no - b.no;
    if (x === null) return 1; // boş değerler her zaman sonda
    if (y === null) return -1;
    return (x - y) * sort.dir || a.no - b.no;
  }), [rows, sort]);

  const toggle = (key: SortKey) => setSort((s) => (s.key === key ? { key, dir: (s.dir * -1) as 1 | -1 } : { key, dir: 1 }));
  const measurable = rows.filter((r) => r.it?.status === "Tamam").length;
  const insufficient = rows.length > 0 && rows.every((r) => r.it?.status === "Yetersiz veri" || r.it?.status === "İptal");
  const n = set.studentCount;

  const Th = ({ k, children, right }: { k: SortKey; children: ReactNode; right?: boolean }) => (
    <th className={right ? "text-right" : ""} aria-sort={sort.key === k ? (sort.dir === 1 ? "ascending" : "descending") : undefined}>
      <button type="button" onClick={() => toggle(k)} className={`inline-flex items-center gap-1 hover:text-stone-900 print:hidden ${sort.key === k ? "text-stone-900" : ""} ${right ? "flex-row-reverse" : ""}`}>
        {children}
        <span className={`text-[10px] ${sort.key === k ? "text-orange-600" : "text-stone-300"}`}>{sort.key === k ? (sort.dir === 1 ? "▲" : "▼") : "↕"}</span>
      </button>
      <span className="hidden print:inline">{children}</span>
    </th>
  );

  return (
    <section className="card p-5">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2>Madde analizi{label && <span className="ml-2 text-sm font-normal text-stone-400">{label}</span>}</h2>
          <p className="text-xs text-stone-500">
            p: güçlük indeksi ({mc ? "doğru oranı" : "ortalama / maksimum puan"}) · D: ayırt edicilik (üst %27 − alt %27) · r_pbis: {mc ? "nokta-çift serili" : "madde-toplam"} korelasyon.
            Sütun başlıklarına tıklayarak sıralayın.
          </p>
        </div>
        <div className="text-xs text-stone-500">Katılan: <b className="tabular-nums">{n}</b> · analiz edilen soru: <b className="tabular-nums">{measurable}</b></div>
      </div>

      {insufficient && n < 20 && (
        <p className="mt-3 rounded-lg bg-amber-50 px-3 py-2 text-xs text-amber-900">
          Katılan öğrenci sayısı 20'nin altında olduğu için güçlük ve ayırt edicilik hesaplanmadı (Yetersiz veri). İptal edilen sorular analiz dışıdır.
        </p>
      )}
      {isAll && missing.size > 0 && (
        <p className="mt-3 text-xs text-amber-700">Diğer kitapçıklarla eşleşmeyen sorular "Eşleşmedi" olarak gösterilir ve analiz edilmez.</p>
      )}

      <div className="table-wrap mt-3 max-h-[28rem]">
        <table className="table tabular-nums">
          <thead>
            <tr>
              <Th k="no">Soru</Th>
              {mc ? <th>Doğru cevap</th> : <Th k="max" right>Soru puanı</Th>}
              {!mc && <Th k="mean" right>Ortalama</Th>}
              {!mc && <Th k="std" right>Std.</Th>}
              {!mc && <Th k="zero" right>0 puan</Th>}
              {!mc && <Th k="partial" right>Kısmi</Th>}
              {!mc && <Th k="full" right>Tam</Th>}
              {!mc && <th className="text-center">Dağılım</th>}
              <Th k="correct" right>{mc ? "Doğru %" : "Başarı %"}</Th>
              {mc && <Th k="wrong" right>Yanlış %</Th>}
              {mc && <Th k="blank" right>Boş %</Th>}
              <Th k="p" right>p</Th>
              <Th k="d" right>D</Th>
              <Th k="r" right>r_pbis</Th>
              <th>Güçlük</th>
              <th>Ayırt edicilik</th>
            </tr>
          </thead>
          <tbody>
            {sorted.map((r) => {
              const ok = r.it?.status === "Tamam";
              const status = r.it?.status ?? (missing.has(r.no) ? "Eşleşmedi" : "—");
              return (
                <tr key={r.no}>
                  <td className="font-medium text-stone-900">{r.no}</td>
                  {mc ? (
                    <td>{r.correctAnswer === "Tümü" || r.correctAnswer === "İptal" ? <span className="text-stone-400">{r.correctAnswer === "Tümü" ? "herkese doğru" : "iptal"}</span> : r.correctAnswer.length > 1 ? <span title="Birden fazla şık doğru kabul edildi">{r.correctAnswer.split("").join("/")}</span> : r.correctAnswer}</td>
                  ) : <td className="text-right">{fmt(r.maxPoints)}</td>}
                  {!mc && <td className="text-right">{fmt(r.mean)}</td>}
                  {!mc && <td className="text-right">{r.dist ? fmt(r.dist.stdDev) : "—"}</td>}
                  {!mc && <td className="text-right">{r.dist?.zero ?? "—"}</td>}
                  {!mc && <td className="text-right">{r.dist?.partial ?? "—"}</td>}
                  {!mc && <td className="text-right">{r.dist?.full ?? "—"}</td>}
                  {!mc && <td><MiniHistogram bins={r.dist?.histogram} /></td>}
                  <td className={`text-right ${r.correct < 40 && r.it?.status !== "İptal" ? "text-red-600" : ""}`}>{r.it?.status === "Eşleşmedi" ? "—" : fmt(r.correct, 1)}</td>
                  {mc && <td className="text-right">{r.it?.wrongRate == null ? "—" : fmt(r.it.wrongRate, 1)}</td>}
                  {mc && <td className="text-right">{r.it?.blankRate == null ? "—" : fmt(r.it.blankRate, 1)}</td>}
                  <td className="text-right">{ok ? fixed2(r.it!.p) : "—"}</td>
                  <td className="text-right">{ok ? fixed2(r.it!.d) : "—"}</td>
                  <td className="text-right">{ok ? fixed2(r.it!.rPbis) : "—"}</td>
                  {ok ? (
                    <>
                      <td><span className={`badge ${pTone[r.it!.pLabel ?? ""] ?? ""}`}>{r.it!.pLabel}</span></td>
                      <td><span className={`badge ${dTone[r.it!.dLabel ?? ""] ?? ""}`}>{r.it!.dLabel}</span></td>
                    </>
                  ) : (
                    <td colSpan={2} className="text-xs text-stone-400">{status}</td>
                  )}
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
      <p className="mt-2 text-[11px] leading-relaxed text-stone-400">
        p: ≥0,80 çok kolay · 0,60–0,79 kolay · 0,40–0,59 orta · 0,20–0,39 zor · &lt;0,20 çok zor. D: ≥0,40 çok iyi · 0,30–0,39 iyi · 0,20–0,29 düzeltilmeli · &lt;0,20 zayıf.
      </p>
    </section>
  );
}

/** Açık uçlu soru puan dağılımı: soru puanının %0–20 … %80–100 dilimleri. */
function MiniHistogram({ bins }: { bins?: number[] }) {
  if (!bins) return <span className="text-stone-300">—</span>;
  const max = Math.max(...bins, 1);
  return (
    <span className="mx-auto inline-flex h-6 items-end gap-0.5" title={`%0–20: ${bins[0]} · %20–40: ${bins[1]} · %40–60: ${bins[2]} · %60–80: ${bins[3]} · %80–100: ${bins[4]}`}>
      {bins.map((b, i) => <span key={i} className="w-1.5 rounded-sm" style={{ height: `${Math.max(2, (b / max) * 24)}px`, background: b ? BAR : "#e7e5e4" }} />)}
    </span>
  );
}

// ------------------------------------------------------------------ öğrenme çıktısı ek bilgileri

export function OutcomeExtraLine({ r, code }: { r: Report; code: string }) {
  const x = r.outcomeExtras?.find((e) => e.code === code);
  if (!x) return null;
  return (
    <div className="mt-0.5 text-xs text-stone-400">
      {x.questionCount} soru · {fmt(x.totalPoints)} puan · {x.studentCount} öğrenci
      {x.status !== "Ölçüldü" && <span className="ml-1 font-medium text-amber-700">· {x.status}</span>}
    </div>
  );
}

export function UnmeasuredOutcomes({ r }: { r: Report }) {
  if (!r.unmeasured?.length) return null;
  return (
    <div className="mt-5 rounded-xl border border-dashed border-stone-200 px-4 py-3">
      <div className="text-xs font-semibold uppercase tracking-wide text-stone-500">Ölçülmedi</div>
      <p className="mt-0.5 text-xs text-stone-400">Bu sınavda hiçbir soru ile ilişkilendirilmeyen ders çıktıları</p>
      <ul className="mt-2 space-y-1">
        {r.unmeasured.map((u) => (
          <li key={u.code} className="flex items-start gap-2 text-sm text-stone-600">
            <span className="badge bg-stone-100 text-stone-500">{u.code}</span>
            <span>{u.description}</span>
          </li>
        ))}
      </ul>
    </div>
  );
}

// ------------------------------------------------------------------ öğrenci çıktı başarısı + örnek kâğıtlar

export function StudentOutcomeLine({ s }: { s: ReportStudent }) {
  if (s.absent || !s.outcomeScores?.length) return null;
  return (
    <div className="mt-2 flex flex-wrap gap-1.5 text-xs">
      <span className="text-stone-400">Çıktı başarısı:</span>
      {s.outcomeScores.map((o) => (
        <span key={o.code} className="rounded bg-stone-100 px-1.5 py-0.5 tabular-nums text-stone-700"
          title={`${fmt(o.earned)} / ${fmt(o.max)} puan`}>
          {o.code} <b style={{ color: o.rate < 40 ? LOW : undefined }}>%{fmt(o.rate, 1)}</b>
        </span>
      ))}
    </div>
  );
}

/** Yüksek / orta / düşük başarıyı temsil eden örnek kâğıtlar (üst %27 medyanına, genel medyana, alt %27 medyanına en yakın). */
const GROUPS = [
  { key: "high", label: "Yüksek başarı", hint: "Üst %27'nin medyanına en yakın" },
  { key: "mid", label: "Orta başarı", hint: "Sınıf medyanına en yakın" },
  { key: "low", label: "Düşük başarı", hint: "Alt %27'nin medyanına en yakın" },
] as const;

/**
 * [RAPOR] Örnek kâğıtlar. Öğretim elemanı her gruptan kaç öğrencinin rapora gireceğini sayı kutularıyla seçer (0-5);
 * 0 olan grup gösterilmez. Sayılar sınavda saklanır, PDF/Word/Excel raporları da bu seçimi kullanır.
 */
export function ExemplarCard({ r, onInspect }: { r: Report; onInspect: (no: string) => void }) {
  const ex = r.exemplars;
  const qc = useQueryClient();
  const toast = useToast();
  const canEdit = (r.canWrite ?? true) && (r.viewer ?? "Writer") === "Writer";
  const saved = { high: ex?.highCount ?? 1, mid: ex?.midCount ?? 1, low: ex?.lowCount ?? 1 };
  const [counts, setCounts] = useState(saved);
  useEffect(() => { setCounts({ high: ex?.highCount ?? 1, mid: ex?.midCount ?? 1, low: ex?.lowCount ?? 1 }); }, [ex?.highCount, ex?.midCount, ex?.lowCount]);
  const dirty = counts.high !== saved.high || counts.mid !== saved.mid || counts.low !== saved.low;
  const save = useMutation({
    mutationFn: () => api.put(`/exams/${r.exam.id}/report/exemplars`, counts),
    onSuccess: async () => { await qc.invalidateQueries({ queryKey: ["report", String(r.exam.id)] }); toast.success("Örnek kâğıt sayıları kaydedildi."); },
    onError: (e) => toast.error(errorText(e)),
  });
  if (!ex) return null;
  const listOf = (k: "high" | "mid" | "low") => {
    const list = k === "high" ? ex.highList : k === "mid" ? ex.midList : ex.lowList;
    const one = k === "high" ? ex.high : k === "mid" ? ex.mid : ex.low;
    return (list ?? (one ? [one] : [])).map((no) => r.students.find((s) => s.studentNo === no)).filter((s): s is ReportStudent => !!s);
  };
  const groups = GROUPS.map((g) => ({ ...g, items: listOf(g.key) })).filter((g) => saved[g.key] > 0 && g.items.length > 0);
  if (groups.length === 0 && !canEdit) return null;
  const mc = r.exam.method === "MultipleChoice";
  return (
    <section className="card p-5">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2>Örnek kâğıtlar</h2>
          <p className="text-xs text-stone-500">Her başarı grubunu temsil eden öğrenciler. Toplu raporlarda (PDF/Word/Excel) bu öğrencilerin kimliği gizlenir.</p>
        </div>
        {canEdit && (
          <div className="no-print flex flex-wrap items-end gap-2" data-tour="ornek-sayi">
            {GROUPS.map((g) => (
              <label key={g.key} className="text-[11px] text-stone-500">
                <span className="block">{g.label}</span>
                <input type="number" min={0} max={5} className="input w-16 py-1 text-center tabular-nums" value={counts[g.key]}
                  onChange={(e) => { const v = Math.max(0, Math.min(5, Math.floor(Number(e.target.value) || 0))); setCounts((c) => ({ ...c, [g.key]: v })); }} />
              </label>
            ))}
            <button className="btn-primary btn-sm" disabled={!dirty || save.isPending} onClick={() => save.mutate()}>{save.isPending ? "Kaydediliyor…" : "Uygula"}</button>
          </div>
        )}
      </div>
      {groups.length === 0 ? (
        <p className="mt-3 text-sm text-stone-500">Bütün grupların sayısı 0; raporda örnek kâğıt gösterilmeyecek.</p>
      ) : groups.map((g) => (
        <div key={g.key} className="mt-4">
          <div className="mb-1.5 flex items-baseline gap-2">
            <span className="text-sm font-semibold text-stone-900">{g.label}</span>
            <span className="text-[11px] text-stone-400">{g.hint} · {g.items.length} öğrenci</span>
          </div>
          <div className="grid gap-3 md:grid-cols-3 print:grid-cols-3">
            {g.items.map((s) => (
              <div key={s.studentNo} className="rounded-xl border border-stone-200 p-3">
                <div className="flex items-start justify-between gap-2">
                  <div className="text-sm text-stone-700">{s.fullName}</div>
                  <span className="text-lg font-semibold tabular-nums text-stone-900">{fmt(s.finalScore)}</span>
                </div>
                <div className="font-mono text-xs text-stone-400">{s.studentNo}{s.booklet && ` · Kit. ${s.booklet}`}{mc && ` · ${s.correct}D ${s.wrong}Y ${s.blank}B`}</div>
                <StudentOutcomeLine s={s} />
                <button className="no-print mt-3 text-xs font-medium text-orange-600 hover:text-orange-700" onClick={() => onInspect(s.studentNo)}>Öğrenci bazında incele →</button>
              </div>
            ))}
          </div>
        </div>
      ))}
    </section>
  );
}

/** [RAPOR] Kritik anomali uyarıları: dersi verenlere uyarı kutusu, bölüm başkanı ve dekanlığa tam liste. */
export function AnomalyCard({ r }: { r: Report }) {
  const list = r.anomalies ?? [];
  if (list.length === 0) return null;
  const writer = (r.viewer ?? "Writer") === "Writer";
  return (
    <section className={`rounded-2xl border p-4 ${list.some((a) => a.level === "Kritik") ? "border-red-200 bg-red-50" : "border-amber-200 bg-amber-50"}`}>
      <h2 className="text-base">{writer ? "Dikkat edilmesi gerekenler" : "Kritik anomali uyarıları"}</h2>
      {writer && <p className="text-xs text-stone-600">Rapor gönderildiğinde bu uyarılar bölüm başkanlığı ve dekanlıkta da görünür.</p>}
      <ul className="mt-2 space-y-1 text-sm">
        {list.map((a) => (
          <li key={a.code} className="flex gap-2">
            <span className={`badge shrink-0 ${a.level === "Kritik" ? "bg-red-100 text-red-800" : "bg-amber-100 text-amber-800"}`}>{a.level}</span>
            <span className="text-stone-800">{a.message}</span>
          </li>
        ))}
      </ul>
    </section>
  );
}

// ------------------------------------------------------------------ indirme menüsü

interface Item { label: string; note?: string; formats: { ext: "pdf" | "docx" | "xlsx"; url: string }[]; file: string }

/** "İndir" menüsü: rapor türü × PDF / Word / Excel. */
export function DownloadMenu({ r }: { r: Report }) {
  const e = r.exam;
  const toast = useToast();
  const [open, setOpen] = useState(false);
  const [busy, setBusy] = useState<string | null>(null);
  const box = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return;
    const close = (ev: MouseEvent) => { if (box.current && !box.current.contains(ev.target as Node)) setOpen(false); };
    const key = (ev: KeyboardEvent) => ev.key === "Escape" && setOpen(false);
    document.addEventListener("mousedown", close);
    document.addEventListener("keydown", key);
    return () => { document.removeEventListener("mousedown", close); document.removeEventListener("keydown", key); };
  }, [open]);

  const type = examTypeLabel[e.type].replace("ü", "u");
  const base = `${e.courseCode}_${type}`;
  const items: Item[] = [
    { label: "Sınav raporu", note: "Yönetici özeti, madde ve çeldirici analizi, imza; ekte şık dağılımı. Excel: resmî analiz formu", file: `${base}_Sinav_Raporu`,
      formats: [{ ext: "pdf", url: `/exams/${e.id}/report.pdf` }, { ext: "docx", url: `/exams/${e.id}/report.docx` }, { ext: "xlsx", url: `/exams/${e.id}/report.xlsx` }] },
    { label: "Öğrenci performans raporu (kimlikli)", note: "Yalnızca sizin için: ad, numara, harf, risk grubu. Excel'de soru soru hata listesi", file: `${base}_Ogrenci_Performans_Raporu`,
      formats: (["pdf", "docx", "xlsx"] as const).map((x) => ({ ext: x, url: `/exams/${e.id}/students-report.${x}?kimlik=1` })) },
    { label: "Öğrenci performans raporu (paylaşım)", note: "Aynı içerik; numara ve adlar gizlenir", file: `${base}_Ogrenci_Performans_Raporu_Paylasim`,
      formats: (["pdf", "docx", "xlsx"] as const).map((x) => ({ ext: x, url: `/exams/${e.id}/students-report.${x}` })) },
    { label: "Ders öğrenme çıktısı raporu", note: "Çıktı başarısı, ilişkili PÇ, karşılaştırma, soru-çıktı matrisi", file: `${base}_Ogrenme_Ciktisi_Raporu`,
      formats: (["pdf", "docx", "xlsx"] as const).map((x) => ({ ext: x, url: `/exams/${e.id}/outcomes-report.${x}` })) },
    { label: "İyileştirme raporu", note: "Ders geneli: tespitler, kabul edilen önlemler, önceki dönem önlemlerinin etkisi", file: `${e.courseCode}_Iyilestirme_Raporu`,
      formats: (["pdf", "docx"] as const).map((x) => ({ ext: x, url: `/courses/${e.courseId}/improvement-report.${x}` })) },
  ];
  // [RAPOR] rol bazlı: öğrenci performans raporu ve Excel analiz formu (öğrenci listesi) yalnızca dersi verenlere; çıktı raporu dekanlığa kapalı
  const viewer = r.viewer ?? "Writer";
  if (viewer !== "Writer") {
    items[0] = { ...items[0], formats: items[0].formats.filter((f) => f.ext !== "xlsx"), note: viewer === "Dean" ? "Sınıf geneli özet" : "Sınıf analizi, sorunlu sorular ve çıktı analizleri" };
    items.splice(1, 2);
    if (viewer === "Dean") items.splice(1, 1);
  }
  const names = { pdf: "PDF", docx: "Word", xlsx: "Excel" } as const;

  const get = async (it: Item, f: Item["formats"][number]) => {
    const key = `${it.label}:${f.ext}`;
    setBusy(key);
    try {
      await download(f.url, `${it.file}.${f.ext}`);
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setBusy(null);
    }
  };

  return (
    <div ref={box} className="relative">
      <button className="btn-primary" onClick={() => setOpen((o) => !o)} aria-haspopup="menu" aria-expanded={open}>
        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4">
          <path d="M12 3v12m0 0 4-4m-4 4-4-4M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-2" />
        </svg>
        İndir
        <svg viewBox="0 0 20 20" fill="currentColor" className={`h-4 w-4 transition ${open ? "rotate-180" : ""}`}><path fillRule="evenodd" clipRule="evenodd" d="M5.2 7.2a.75.75 0 0 1 1.06 0L10 10.94l3.74-3.74a.75.75 0 1 1 1.06 1.06l-4.27 4.27a.75.75 0 0 1-1.06 0L5.2 8.26a.75.75 0 0 1 0-1.06Z" /></svg>
      </button>
      {open && (
        <div role="menu" className="absolute right-0 z-40 mt-2 w-[22rem] rounded-xl border border-stone-200 bg-white p-1.5 shadow-xl shadow-stone-900/10">
          {items.map((it) => (
            <div key={it.label} role="group" className="rounded-lg px-3 py-2 hover:bg-stone-50">
              <div className="text-sm font-medium text-stone-900">{it.label}</div>
              {it.note && <div className="text-[11px] text-stone-400">{it.note}</div>}
              <div className="mt-1.5 flex gap-1.5">
                {it.formats.map((f) => {
                  const k = `${it.label}:${f.ext}`;
                  return (
                    <button key={f.ext} role="menuitem" disabled={busy !== null} onClick={() => get(it, f)}
                      className="btn-outline btn-sm min-w-[4.5rem]">
                      {busy === k ? "Hazırlanıyor…" : names[f.ext]}
                    </button>
                  );
                })}
              </div>
            </div>
          ))}
        </div>
      )}
    </div>
  );
}
