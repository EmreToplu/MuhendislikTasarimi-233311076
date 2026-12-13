import { cloneElement, useMemo, useState, type ReactElement, type ReactNode } from "react";
import { usePageTour } from "../components/Tour";
import { Link, useParams } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Bar, BarChart, CartesianGrid, Cell, ResponsiveContainer, Tooltip as ReTooltip, XAxis, YAxis } from "recharts";
import { api, download } from "../api/client";
import type { Course, TermData, TermRow } from "../api/types";
import { Alert, ErrorText, Logo, Modal, PageHeader, Spinner, StatTile, Tooltip, usePrinting } from "../components/ui";
import { HEAD_REPORTS_PATH, fmt, letterTooltip } from "../lib/labels";
import { useAuth } from "../auth/AuthContext";

/** [ROLLER] Bölüm başkanı (dersi vermiyorsa) ders sayfasına dönemez; geri bağlantı Bölüm Yönetimi > Raporlar. */
function useCourseBack(c: Course | undefined): { to: string; label: string } {
  const head = useAuth().user?.role === "DepartmentHead";
  return !c ? { to: "/", label: "" } : c.canWrite === false && head
    ? { to: HEAD_REPORTS_PATH, label: "Bölüm Yönetimi · Raporlar" }
    : { to: `/ders/${c.id}`, label: `${c.code} · ${c.name}` };
}
// [RAPOR2]
import type { TermReport } from "../api/rapor2Types";
import ComparisonSection from "../components/ComparisonSection";
import TermOutcomesCard from "../components/TermOutcomesCard";
import { FormatMenu } from "../components/FormatMenu";
import { TermFlowPanel, useTermFlow } from "../components/ReportFlow"; // [RAPOR]
import type { TermReport as TermReportT } from "../api/rapor2Types";

const BAR = "#60a5fa";     // gök mavisi (rapor sayfasıyla aynı)
const BAR_STRONG = "#3b82f6";
const FAIL = "#dc2626";
const GRID = "#f1f0ef";
const AXIS = { fontSize: 11, fill: "#78716c" };
const TIP = { borderRadius: 8, border: "1px solid #e7e5e4", fontSize: 12 };

/** "c:<bileşen>" = plan bileşeni sütunu ([SINAV]) */
type SortKey = "no" | "name" | "midterm" | "final" | "makeup" | "term" | "letter" | `c:${string}`;
type Filter = { kind: "all" } | { kind: "letter"; letter: string } | { kind: "pass" } | { kind: "fail" };

/** Dönem Değerlendirme: vize + final/bütünleme → dönem puanı → harf notu. */
export default function TermPage() {
  usePageTour("donem");
  const { courseId } = useParams();
  const course = useQuery({ queryKey: ["course", courseId], queryFn: () => api.get<Course>(`/courses/${courseId}`) });
  const term = useQuery({ queryKey: ["term", courseId], queryFn: () => api.get<TermData>(`/courses/${courseId}/term`), staleTime: 0 });
  const back = useCourseBack(course.data);
  // [RAPOR2] dönem sonu çıktı başarısı + önceki dönemlerle karşılaştırma (PDF/Word raporundaki aynı DTO)
  const report = useQuery({
    queryKey: ["term-report", courseId],
    queryFn: () => api.get<TermReport>(`/courses/${courseId}/term-report`),
    enabled: term.data?.available === true,
    staleTime: 0,
  });
  const [search, setSearch] = useState("");
  const [filter, setFilter] = useState<Filter>({ kind: "all" });
  const [sort, setSort] = useState<{ key: SortKey; dir: 1 | -1 }>({ key: "no", dir: 1 });
  const [dlError, setDlError] = useState<unknown>(null);
  const printing = usePrinting();
  const qc = useQueryClient();
  const [finalizeOpen, setFinalizeOpen] = useState(false); // [SINAV] dönem notlarını kesinleştirme
  const [reason, setReason] = useState("");
  const finalize = useMutation({
    mutationFn: () => api.post<TermData>(`/courses/${courseId}/term/finalize`, { reason: reason.trim() || null }),
    onSuccess: async () => {
      setFinalizeOpen(false);
      setReason("");
      await qc.invalidateQueries({ queryKey: ["term", courseId] });
      await qc.invalidateQueries({ queryKey: ["term-report", courseId] }); // [RAPOR2]
    },
  });

  const t = term.data;
  const flow = useTermFlow(courseId).data;   // [RAPOR]

  // Geçme/kalma yöneticinin harf aralıklarına göre: katsayısı 0 olan harf = kaldı
  const failing = useMemo(() => new Set((t?.ranges ?? []).filter((r) => r.coefficient <= 0).map((r) => r.letter)), [t]);
  const isPass = (r: TermRow) => r.letter !== null && !failing.has(r.letter);

  if (term.isLoading || course.isLoading) return <Spinner />;
  if (term.error || course.error) return <ErrorText error={term.error || course.error} />;
  const c = course.data!;

  if (!t!.available) {
    return (
      <div>
        <Link to={back.to} className="text-sm text-stone-500 hover:underline">← {back.label}</Link>
        <PageHeader title="Dönem Değerlendirme" />
        <Alert kind="info">{t!.reason}</Alert>
      </div>
    );
  }
  const d = t!;
  const ranges = [...d.ranges].sort((a, b) => b.min - a.min);
  // [RAPOR] Bölüm başkanı / dekanlık: öğrenci bazlı notlar gelmez; özet, harf dağılımı ve dönem raporu gösterilir
  if (!(c.canWrite ?? true)) return <TermReviewerView c={c} d={d} report={report.data} reportError={report.error} flow={flow} />;

  // ---------------------------------------------------------------- özet
  const graded = d.rows.filter((r) => r.termScore !== null);
  const termScores = graded.map((r) => r.termScore!);
  const passed = graded.filter(isPass).length;
  const failed = graded.length - passed;
  const pct = (n: number) => (graded.length ? `%${fmt((n / graded.length) * 100, 0)}` : undefined);

  const avgOf = (vals: (number | null)[]) => {
    const v = vals.filter((x): x is number => x !== null);
    return v.length ? { avg: v.reduce((a, b) => a + b, 0) / v.length, n: v.length } : null;
  };
  // [SINAV] Plan bileşenleri (Vize, Final, Proje …); eski sunucu yanıtında yoksa Vize + Final
  const comps = d.components && d.components.length > 0 ? d.components : [
    { key: "Vize", label: "Vize", weight: d.midtermWeight },
    { key: "Final", label: "Final", weight: d.finalWeight },
  ];
  const cell = (r: TermRow, key: string) =>
    r.components?.[key] ?? (key === "Vize" ? { score: r.midterm, absent: r.midtermAbsent, registered: true }
      : key === "Final" ? { score: r.final, absent: r.finalAbsent, registered: true } : { score: null, absent: false, registered: false });
  const hasFinalComp = comps.some((x) => x.key === "Final");
  const examAverages = [
    ...comps.map((x) => ({ name: x.label, ...avgOf(d.rows.map((r) => cell(r, x.key).score)) })),
    ...(d.hasMakeup ? [{ name: "Bütünleme", ...avgOf(d.rows.map((r) => r.makeup)) }] : []),
    { name: "Dönem", ...avgOf(termScores) },
  ].map((x) => ({ name: x.name, avg: x.avg === undefined ? 0 : Math.round(x.avg * 100) / 100, n: x.n ?? 0 }));

  const letterData = ranges.map((r) => ({ letter: r.letter, count: d.rows.filter((x) => x.letter === r.letter).length, fail: failing.has(r.letter) }));

  const bins = Array.from({ length: 10 }, (_, i) => ({ label: i === 9 ? "90–100" : `${i * 10}–${i * 10 + 9}`, count: 0 }));
  termScores.forEach((s) => bins[Math.min(9, Math.floor(s / 10))].count++);

  // ---------------------------------------------------------------- tablo
  const q = search.trim().toLocaleLowerCase("tr");
  const filtered = d.rows.filter((r) => {
    if (q && !r.studentNo.includes(q) && !r.fullName.toLocaleLowerCase("tr").includes(q)) return false;
    if (filter.kind === "letter") return r.letter === filter.letter;
    if (filter.kind === "pass") return isPass(r);
    if (filter.kind === "fail") return r.termScore !== null && !isPass(r);
    return true;
  });
  const letterRank = (l: string | null) => (l ? ranges.findIndex((r) => r.letter === l) : 999);
  const val = (r: TermRow, k: SortKey): number | string => {
    switch (k) {
      case "no": return r.studentNo;
      case "name": return r.fullName;
      case "midterm": return r.midterm ?? -1;
      case "final": return r.final ?? -1;
      case "makeup": return r.makeup ?? -1;
      case "term": return r.termScore ?? -1;
      case "letter": return -letterRank(r.letter);
      default: return k.startsWith("c:") ? cell(r, k.slice(2)).score ?? -1 : "";
    }
  };
  const rows = [...filtered].sort((a, b) => {
    const x = val(a, sort.key), y = val(b, sort.key);
    const cmp = typeof x === "string" ? x.localeCompare(y as string, "tr") : x - (y as number);
    return cmp * sort.dir;
  });
  const toggleSort = (key: SortKey) =>
    setSort((s) => (s.key === key ? { key, dir: s.dir === 1 ? -1 : 1 } : { key, dir: key === "no" || key === "name" ? 1 : -1 }));

  const excel = async () => {
    setDlError(null);
    try {
      await download(`/courses/${c.id}/term.xlsx`, `${c.code}_${c.academicYear}_Donem_Notlari.xlsx`);
    } catch (e) {
      setDlError(e);
    }
  };

  const planText = comps.map((x) => `${x.label} %${fmt(x.weight)}`).join(" + ");
  const ruleText = d.makeupRule === "MakeupReplacesFinal"
    ? "Bütünlemeye giren öğrencide bütünleme notu esas alınır"
    : "Final ve bütünlemeden yüksek olan esas alınır";

  return (
    <div className="space-y-6">
      {/* Yazdırmada görünen başlık */}
      <div className="hidden items-center gap-3 print:flex">
        <Logo size={44} />
        <div>
          <div className="text-sm font-semibold">Selçuk Üniversitesi · Dönem Değerlendirme</div>
          <div className="text-xs">{c.code} {c.name} · {c.academicYear}</div>
        </div>
      </div>

      <div>
        <Link to={back.to} className="no-print inline-flex items-center gap-1 text-sm text-stone-500 hover:text-stone-900">
          <span aria-hidden>←</span> {back.label}
        </Link>
        <div className="print:hidden">
        <PageHeader
          title="Dönem Değerlendirme"
          subtitle={`${c.code} · ${c.name} · ${c.academicYear}`}
          actions={
            <div className="no-print flex gap-2">
              <button className="btn-outline" onClick={() => window.print()}>
                <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4">
                  <path d="M7 9V3h10v6M7 18H5a2 2 0 0 1-2-2v-5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v5a2 2 0 0 1-2 2h-2M7 14h10v7H7z" />
                </svg>
                Yazdır
              </button>
              <button className={d.finalized ? "btn-outline" : "btn-gold"} onClick={() => setFinalizeOpen(true)}
                title="Dönem notlarını arşivler; sonradan değişen kurallar bu sonucu etkilemez">
                {d.finalized ? "Yeniden kesinleştir" : "Dönem notlarını kesinleştir"}
              </button>
              <FormatMenu label="Dönem raporu" className="btn-outline" fileBase={`${c.code}_${c.academicYear}_Donem_Degerlendirme_Raporu`}
                urlFor={(ext) => `/courses/${c.id}/term-report.${ext}`} />
              <button className="btn-primary" onClick={excel}>
                <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4">
                  <path d="M12 3v12m0 0 4-4m-4 4-4-4M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-2" />
                </svg>
                Excel indir
              </button>
            </div>
          }
        />
        </div>
        {flow && <div className="-mt-2 mb-4"><TermFlowPanel courseId={c.id} flow={flow} /></div>}
        <div className="-mt-3 flex flex-wrap items-center gap-2 text-xs text-stone-500 print:mt-0 print:gap-1 print:text-[9px]">
          <span className="rounded-md bg-stone-100 px-2 py-1">{d.hasMakeup && hasFinalComp ? planText.replace(/Final %/, "Final / Bütünleme %") : planText}</span>
          {d.customPlan && <span className="rounded-md bg-orange-50 px-2 py-1 text-orange-700">Derse özel değerlendirme planı</span>}
          {hasFinalComp && <span className="rounded-md bg-stone-100 px-2 py-1">{ruleText}</span>}
          <span className="rounded-md bg-stone-100 px-2 py-1">
            {d.finalized ? "Harf notları kesinleştirildiği andaki kurallara göre" : "Harf notları dönemin geçerli kural sürümüne göre"}
          </span>
        </div>
        <ErrorText error={dlError} />
      </div>

      {/* [SINAV] Kesinleştirme durumu */}
      {d.finalized && !d.stale && (
        <Alert kind="success">
          Dönem notları <b>{d.finalizedAt ? new Date(d.finalizedAt).toLocaleString("tr-TR") : ""}</b> tarihinde{d.finalizedBy ? <> <b>{d.finalizedBy}</b> tarafından</> : ""} kesinleştirildi.
          Bu sonuç kayıtlı değerlerden okunur; sonradan değiştirilen not kuralları ya da ağırlıklar bu dersi etkilemez.
          {d.finalizeReason && <> Gerekçe: {d.finalizeReason}</>}
        </Alert>
      )}
      {d.finalized && d.stale && (
        <Alert kind="warning">
          <div className="flex flex-wrap items-center justify-between gap-3">
            <span>
              Dönem notları kesinleştirildikten sonra <b>{d.staleCount}</b> öğrencinin notu değişti. Aşağıdaki liste kesinleştirilmiş (kayıtlı) sonuçları gösterir;
              güncel sonuçlara geçmek için yeniden kesinleştirin (gerekçe zorunludur).
            </span>
            <button className="btn-gold btn-sm no-print" onClick={() => setFinalizeOpen(true)}>Yeniden kesinleştir</button>
          </div>
        </Alert>
      )}

      {/* Özet */}
      <div data-tour="donem-kutular" className="grid grid-cols-2 gap-3 md:grid-cols-4 print:grid-cols-4 print:gap-2">
        <StatTile label="Toplam öğrenci" value={d.rows.length}
          hint={graded.length !== d.rows.length ? `${graded.length} öğrenciye harf notu verildi` : "Tümüne harf notu verildi"} />
        <StatTile label="Sınıf ortalaması (dönem puanı)" value={fmt(termScores.length ? termScores.reduce((a, b) => a + b, 0) / termScores.length : null)}
          hint={termScores.length ? `En düşük ${Math.min(...termScores)} · en yüksek ${Math.max(...termScores)}` : undefined} />
        <StatTile label="Dersi geçen" value={<span className="text-emerald-700">{passed}</span>} sub="öğrenci" hint={pct(passed)} />
        <StatTile label="Dersten kalan" value={<span className={failed ? "text-red-600" : ""}>{failed}</span>} sub="öğrenci" hint={pct(failed)} />
      </div>

      {/* Grafikler */}
      <div data-tour="donem-grafik" className="grid gap-4 lg:grid-cols-3 print:grid-cols-3 print:gap-2">
        <ChartCard printing={printing} title="Sınav ortalamaları" hint="Sınava girenlerin ortalaması; dönem puanı karşılaştırma için">
          <BarChart data={examAverages} margin={{ top: 18, right: 4, left: -24, bottom: 0 }}>
            <CartesianGrid vertical={false} stroke={GRID} />
            <XAxis dataKey="name" tick={{ ...AXIS, fontSize: printing ? 8 : 11 }} axisLine={{ stroke: "#e7e5e4" }} tickLine={false} interval={0}
              tickFormatter={(l: string) => (printing && l === "Bütünleme" ? "Büt." : l)} />
            <YAxis domain={[0, 100]} ticks={[0, 25, 50, 75, 100]} tick={{ ...AXIS, fill: "#a8a29e" }} axisLine={false} tickLine={false} />
            <ReTooltip cursor={{ fill: "rgba(96,165,250,0.12)" }} contentStyle={TIP}
              formatter={(v: number, _n, p) => [`${fmt(v)} (${p.payload.n} öğrenci)`, "Ortalama"]} />
            <Bar dataKey="avg" radius={[4, 4, 0, 0]} maxBarSize={44} isAnimationActive={false}
              label={{ position: "top", fontSize: 11, fill: "#57534e", formatter: (v: number) => (v ? fmt(v, 1) : "") }}>
              {examAverages.map((x) => <Cell key={x.name} fill={x.name === "Dönem" ? BAR_STRONG : BAR} />)}
            </Bar>
          </BarChart>
        </ChartCard>

        <ChartCard printing={printing} title="Harf notu dağılımı" hint={<>Çubuğa tıklayınca tabloda yalnızca o harf gösterilir · <span className="text-red-600">■</span> kalan</>}>
          <BarChart data={letterData} margin={{ top: 18, right: 4, left: -24, bottom: 0 }}>
            <CartesianGrid vertical={false} stroke={GRID} />
            <XAxis dataKey="letter" tick={{ ...AXIS, fontSize: printing ? 8 : 11 }} axisLine={{ stroke: "#e7e5e4" }} tickLine={false} interval={0} />
            <YAxis allowDecimals={false} tick={{ ...AXIS, fill: "#a8a29e" }} axisLine={false} tickLine={false} />
            <ReTooltip cursor={{ fill: "rgba(96,165,250,0.12)" }} contentStyle={TIP}
              formatter={(v: number) => [`${v} öğrenci`, "Sayı"]} labelFormatter={(l) => letterTooltip(String(l), d.ranges)} />
            <Bar dataKey="count" radius={[4, 4, 0, 0]} maxBarSize={36} isAnimationActive={false} cursor="pointer"
              onClick={(x: { letter?: string }) => x.letter && setFilter({ kind: "letter", letter: x.letter })}
              label={{ position: "top", fontSize: 11, fill: "#57534e", formatter: (v: number) => (v ? v : "") }}>
              {letterData.map((x) => (
                <Cell key={x.letter} fill={x.fail ? FAIL : BAR}
                  fillOpacity={filter.kind === "letter" && filter.letter !== x.letter ? 0.35 : 1} />
              ))}
            </Bar>
          </BarChart>
        </ChartCard>

        <ChartCard printing={printing} title="Puan dağılımı" hint="Dönem puanlarının aralıklara göre dağılımı">
          <BarChart data={bins} margin={{ top: 18, right: 4, left: -24, bottom: 0 }}>
            <CartesianGrid vertical={false} stroke={GRID} />
            <XAxis dataKey="label" tick={{ ...AXIS, fontSize: printing ? 7 : 10 }} axisLine={{ stroke: "#e7e5e4" }} tickLine={false} interval={0}
              tickFormatter={(l: string) => (printing ? l.split("–")[0] : l)} />
            <YAxis allowDecimals={false} tick={{ ...AXIS, fill: "#a8a29e" }} axisLine={false} tickLine={false} />
            <ReTooltip cursor={{ fill: "rgba(96,165,250,0.12)" }} contentStyle={TIP}
              formatter={(v: number) => [`${v} öğrenci`, "Sayı"]} labelFormatter={(l) => `Puan ${l}`} />
            <Bar dataKey="count" fill={BAR} radius={[4, 4, 0, 0]} maxBarSize={30} isAnimationActive={false}
              label={{ position: "top", fontSize: 10, fill: "#78716c", formatter: (v: number) => (v ? v : "") }} />
          </BarChart>
        </ChartCard>
      </div>

      {/* Tablo */}
      <section data-tour="donem-tablo" className="card p-5 print:break-inside-auto print:border-0 print:p-0">
        <div className="flex flex-wrap items-end justify-between gap-3">
          <div>
            <h2 className="print:text-sm">Öğrenci notları</h2>
            <p className="text-xs text-stone-500">
              {rows.length === d.rows.length ? `${d.rows.length} öğrenci` : `${d.rows.length} öğrenciden ${rows.length} tanesi gösteriliyor`}
              <span className="print:hidden">{" · "}Sütun başlığına tıklayarak sıralayın.</span>
            </p>
          </div>
          <input className="input no-print max-w-xs" placeholder="Öğrenci no veya ad ara…" value={search} onChange={(e) => setSearch(e.target.value)} />
        </div>

        <div className="no-print mt-4 flex flex-wrap gap-1.5">
          <Chip on={filter.kind === "all"} onClick={() => setFilter({ kind: "all" })}>Tümü <Count n={d.rows.length} /></Chip>
          <span className="mx-1 w-px self-stretch bg-stone-200" />
          {letterData.map((l) => (
            <Chip key={l.letter} on={filter.kind === "letter" && filter.letter === l.letter} fail={l.fail} disabled={!l.count}
              title={letterTooltip(l.letter, d.ranges)} onClick={() => setFilter({ kind: "letter", letter: l.letter })}>
              <span className="font-mono">{l.letter}</span> <Count n={l.count} />
            </Chip>
          ))}
          <span className="mx-1 w-px self-stretch bg-stone-200" />
          <Chip on={filter.kind === "pass"} onClick={() => setFilter({ kind: "pass" })}>Geçen <Count n={passed} /></Chip>
          <Chip on={filter.kind === "fail"} fail onClick={() => setFilter({ kind: "fail" })}>Kalan <Count n={failed} /></Chip>
        </div>

        <div className="table-wrap mt-3">
          <table className="table">
            <thead>
              <tr>
                <th className="w-10 text-right text-stone-400">#</th>
                <SortTh k="no" sort={sort} onSort={toggleSort}>Öğrenci No</SortTh>
                <SortTh k="name" sort={sort} onSort={toggleSort}>Ad Soyad</SortTh>
                {comps.map((x) => (
                  <SortTh key={x.key} k={`c:${x.key}`} sort={sort} onSort={toggleSort} right>{x.label}<span className="ml-0.5 font-normal text-stone-400">%{fmt(x.weight)}</span></SortTh>
                ))}
                {hasFinalComp && <SortTh k="makeup" sort={sort} onSort={toggleSort} right>Bütünleme</SortTh>}
                <SortTh k="term" sort={sort} onSort={toggleSort} right>Dönem puanı</SortTh>
                <SortTh k="letter" sort={sort} onSort={toggleSort} center>Harf</SortTh>
                <th className="text-center">Durum</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r, i) => {
                const pass = isPass(r);
                const graded = r.termScore !== null;
                return (
                  <tr key={r.studentNo}>
                    <td className="text-right text-xs tabular-nums text-stone-400">{i + 1}</td>
                    <td className="font-mono text-stone-600">{r.studentNo}</td>
                    <td className="font-medium text-stone-800">{r.fullName}</td>
                    {comps.map((x) => {
                      const cl = cell(r, x.key);
                      return (
                        <td key={x.key} className="text-right tabular-nums">
                          {x.key === "Final" && r.usedMakeup && r.final !== null
                            ? <span className="text-stone-400 line-through" title="Bütünleme notu esas alındı">{fmt(r.final)}</span>
                            : score(cl.score, cl.absent, !cl.registered)}
                        </td>
                      );
                    })}
                    {hasFinalComp && <td className="text-right tabular-nums">
                      {r.usedMakeup
                        ? <span className="inline-flex items-center gap-1.5" title="Finalin yerine geçti">
                            <span className="rounded bg-sky-50 px-1 text-[10px] font-medium text-sky-700 ring-1 ring-inset ring-sky-200 print:bg-transparent print:px-0 print:text-[8px] print:ring-0">esas</span>
                            {fmt(r.makeup)}
                          </span>
                        : score(r.makeup, r.makeupAbsent, !d.hasMakeup)}
                    </td>}
                    <td className="text-right">
                      {graded
                        ? <span className="font-semibold tabular-nums text-stone-900">{r.termScore}</span>
                        : <span className="text-stone-300">—</span>}
                    </td>
                    <td className="text-center">
                      {r.letter ? (
                        <Tooltip text={letterTooltip(r.letter, d.ranges)}>
                          <span className={`inline-block min-w-[2.5rem] rounded-md px-2 py-0.5 font-mono text-sm font-semibold print:min-w-0 print:px-1 print:py-0 print:text-[10px] ${pass ? "bg-sky-50 text-sky-800 ring-1 ring-inset ring-sky-200" : "bg-red-50 text-red-700 ring-1 ring-inset ring-red-200"}`}>
                            {r.letter}
                          </span>
                        </Tooltip>
                      ) : <span className="text-stone-300">—</span>}
                    </td>
                    <td className="text-center text-xs">
                      {!graded ? <span className="text-stone-300">—</span>
                        : pass ? <span className="font-medium text-emerald-700">Geçti</span>
                          : <span className="font-medium text-red-600">Kaldı</span>}
                    </td>
                  </tr>
                );
              })}
              {rows.length === 0 && (
                <tr><td colSpan={20} className="py-8 text-center text-sm text-stone-500">Bu filtreye uyan öğrenci yok.</td></tr>
              )}
            </tbody>
          </table>
        </div>
        {comps.some((x) => !["Vize", "Final"].includes(x.key)) && (
          <p className="mt-2 text-xs text-stone-500 print:text-[9px]">Aynı türden birden fazla bileşen (ör. kısa sınavlar) kendi içinde ortalaması alınarak tek puan sayılır.</p>
        )}
        <p className="mt-2 text-xs text-stone-500 print:text-[9px]">
          G = sınava girmedi (0 kabul edilir) · — = sınava kayıtlı değil
          {hasFinalComp && d.hasMakeup && <> · Üstü çizili final: bütünleme notu esas alındı</>}
          {hasFinalComp && !d.hasMakeup && <> · Bu ders için henüz bütünleme sınavı girilmedi</>}
        </p>
      </section>

      {/* [RAPOR2] Dönem sonu çıktı başarısı ve önceki dönemlerle karşılaştırma */}
      {report.isLoading && <Spinner />}
      {report.error && <ErrorText error={report.error} />}
      {report.data && <TermOutcomesCard report={report.data} />}
      {report.data && <ComparisonSection data={report.data.comparison} />}

      <Modal open={finalizeOpen} title={d.finalized ? "Yeniden kesinleştir" : "Dönem notlarını kesinleştir"} onClose={() => setFinalizeOpen(false)}
        footer={
          <>
            <button className="btn-outline" onClick={() => setFinalizeOpen(false)}>Vazgeç</button>
            <button className="btn-primary" disabled={finalize.isPending || (d.finalized === true && reason.trim().length < 3)} onClick={() => finalize.mutate()}>
              {finalize.isPending ? "Kaydediliyor…" : "Kesinleştir"}
            </button>
          </>
        }>
        <div className="space-y-3">
          <p className="text-sm text-stone-600">
            Mevcut dönem puanları ve harf notları, bu dersin dönemindeki not kuralları ve ağırlıklarıyla birlikte kaydedilir.
            Sonradan yönetim panelinde yapılan ayar değişiklikleri kesinleştirilmiş dersi etkilemez; dönem sayfası ve Excel kayıtlı değerlerden okunur.
          </p>
          <div>
            <label className="label">Gerekçe {d.finalized ? "(zorunlu)" : "(isteğe bağlı)"}</label>
            <textarea className="input min-h-[80px]" value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)}
              placeholder={d.finalized ? "Örn. Öğrenci itirazı sonrası düzeltilen notlar yansıtıldı." : "Örn. Dönem sonu notları ilan edildi."} />
          </div>
          <ErrorText error={finalize.error} />
        </div>
      </Modal>
    </div>
  );
}

function score(v: number | null, absent: boolean, none = false) {
  if (none) return <span className="text-stone-300">—</span>;
  if (absent) return <span className="font-medium text-stone-400" title="Sınava girmedi">G</span>;
  return v === null ? <span className="text-stone-300">—</span> : fmt(v);
}

function ChartCard({ title, hint, printing, children }: { title: string; hint: ReactNode; printing: boolean; children: ReactNode }) {
  return (
    <section className="card p-5 print:rounded-lg print:p-2">
      <h2 className="print:text-xs">{title}</h2>
      <p className="text-xs text-stone-500 print:hidden">{hint}</p>
      <div className="mt-3 h-52 print:mt-1 print:h-auto">
        {/* Yazdırmada sabit boyut: A4 dikey sayfada üç grafik yan yana */}
        {printing
          ? cloneElement(children as ReactElement, { width: 212, height: 140 })
          : <ResponsiveContainer width="100%" height="100%">{children as ReactElement}</ResponsiveContainer>}
      </div>
    </section>
  );
}

function Chip({ on, fail, disabled, title, onClick, children }: {
  on: boolean; fail?: boolean; disabled?: boolean; title?: string; onClick: () => void; children: ReactNode;
}) {
  const tone = on
    ? fail ? "border-red-500 bg-red-500 text-white" : "border-orange-500 bg-orange-500 text-white"
    : fail ? "border-red-200 bg-white text-red-700 hover:bg-red-50" : "border-stone-200 bg-white text-stone-600 hover:border-orange-300 hover:text-stone-900";
  return (
    <button type="button" title={title} disabled={disabled && !on} onClick={onClick}
      className={`inline-flex items-center gap-1.5 rounded-full border px-3 py-1 text-xs font-medium transition disabled:cursor-default disabled:opacity-40 ${tone}`}>
      {children}
    </button>
  );
}

const Count = ({ n }: { n: number }) => <span className="tabular-nums opacity-70">{n}</span>;

function SortTh({ k, sort, onSort, right, center, children }: {
  k: SortKey; sort: { key: SortKey; dir: 1 | -1 }; onSort: (k: SortKey) => void; right?: boolean; center?: boolean; children: ReactNode;
}) {
  const active = sort.key === k;
  return (
    <th className={right ? "text-right" : center ? "text-center" : ""} aria-sort={active ? (sort.dir === 1 ? "ascending" : "descending") : undefined}>
      <button type="button" onClick={() => onSort(k)}
        className={`inline-flex items-center gap-1 hover:text-stone-900 print:hidden ${active ? "text-stone-900" : ""} ${right ? "flex-row-reverse" : ""}`}>
        {children}
        <span className={`text-[10px] ${active ? "text-orange-600" : "text-stone-300"}`}>{active ? (sort.dir === 1 ? "▲" : "▼") : "↕"}</span>
      </button>
      <span className="hidden print:inline">{children}</span>
    </th>
  );
}


/** [RAPOR] Başkan/dekan bakışı: dönem özeti, harf dağılımı, (başkan için) çıktılar ve karşılaştırma; öğrenci listesi yok. */
function TermReviewerView({ c, d, report, reportError, flow }: {
  c: Course; d: TermData; report?: TermReportT; reportError: unknown; flow?: import("../api/types").TermFlow;
}) {
  const ranges = [...d.ranges].sort((a, b) => b.min - a.min);
  const failing = new Set(ranges.filter((r) => r.coefficient <= 0).map((r) => r.letter));
  const counts = new Map(d.letterCounts.map((l) => [l.letter, l.count]));
  const letterData = ranges.map((r) => ({ letter: r.letter, count: counts.get(r.letter) ?? 0, fail: failing.has(r.letter) }));
  const s = report?.summary;
  const dean = report?.viewer === "Dean";
  const back = useCourseBack(c);
  return (
    <div className="space-y-6">
      <div>
        <Link to={back.to} className="no-print inline-flex items-center gap-1 text-sm text-stone-500 hover:text-stone-900">
          <span aria-hidden>←</span> {back.label}
        </Link>
        <PageHeader title="Dönem Değerlendirme" subtitle={`${c.code} · ${c.name} · ${c.academicYear}`}
          actions={<FormatMenu label="Dönem raporu" className="btn-outline" fileBase={`${c.code}_${c.academicYear}_Donem_Degerlendirme_Raporu`}
            urlFor={(ext) => `/courses/${c.id}/term-report.${ext}`} />} />
        {flow && <div className="-mt-2"><TermFlowPanel courseId={c.id} flow={flow} /></div>}
      </div>
      <Alert kind="info">
        {dean
          ? "Dekanlık özeti: dönem sonucu ve harf dağılımı gösterilir. Öğrenci bazlı notlar ve öğrenme çıktısı ayrıntısı gösterilmez."
          : "Bölüm başkanlığı görünümü: öğrenci bazlı notlar gösterilmez; dönem sonucu, harf dağılımı, çıktı başarısı ve önceki dönemlerle karşılaştırma gösterilir."}
      </Alert>
      {s && (
        <div className="grid grid-cols-2 gap-3 md:grid-cols-4">
          <StatTile label="Harf notu verilen" value={s.graded} sub={`/${s.total}`} />
          <StatTile label="Sınıf ortalaması (dönem puanı)" value={fmt(s.average)} />
          <StatTile label="Dersi geçen" value={<span className="text-emerald-700">{s.passed}</span>} hint={s.passRate != null ? `%${fmt(s.passRate, 0)}` : undefined} />
          <StatTile label="Dersten kalan" value={<span className={s.failed ? "text-red-600" : ""}>{s.failed}</span>} hint={s.failRate != null ? `%${fmt(s.failRate, 0)}` : undefined} />
        </div>
      )}
      <section className="card p-5">
        <h2>Harf notu dağılımı</h2>
        <div className="mt-3 h-52">
          <ResponsiveContainer width="100%" height="100%">
            <BarChart data={letterData} margin={{ top: 18, right: 4, left: -24, bottom: 0 }}>
              <CartesianGrid vertical={false} stroke={GRID} />
              <XAxis dataKey="letter" tick={AXIS} axisLine={{ stroke: "#e7e5e4" }} tickLine={false} interval={0} />
              <YAxis allowDecimals={false} tick={{ ...AXIS, fill: "#a8a29e" }} axisLine={false} tickLine={false} />
              <ReTooltip contentStyle={TIP} formatter={(v: number) => [`${v} öğrenci`, "Sayı"]} labelFormatter={(l) => letterTooltip(String(l), d.ranges)} />
              <Bar dataKey="count" radius={[4, 4, 0, 0]} maxBarSize={36} isAnimationActive={false}
                label={{ position: "top", fontSize: 11, fill: "#57534e", formatter: (v: number) => (v ? v : "") }}>
                {letterData.map((x) => <Cell key={x.letter} fill={x.fail ? FAIL : BAR} />)}
              </Bar>
            </BarChart>
          </ResponsiveContainer>
        </div>
      </section>
      {reportError ? <ErrorText error={reportError} /> : null}
      {report && !dean && <TermOutcomesCard report={report} />}
      {report && <ComparisonSection data={report.comparison} />}
    </div>
  );
}
