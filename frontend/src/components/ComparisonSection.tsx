// [RAPOR2] "Önceki dönemlerle karşılaştırma": aynı ders kodunun dönemleri yan yana (tablo + basit çubuk grafik).
// Veri sunucudaki Comparison DTO'sundan gelir; PDF/Word raporundaki aynı bölümle aynı değerleri gösterir.
import { Bar, BarChart, CartesianGrid, Cell, ResponsiveContainer, Tooltip as ReTooltip, XAxis, YAxis } from "recharts";
import type { Comparison, ComparisonCell } from "../api/rapor2Types";
import { fmt } from "../lib/labels";

const BAR = "#60a5fa";        // gök mavisi
const BAR_STRONG = "#3b82f6"; // bu dönem
const LOW = "#dc2626";
const GRID = "#f1f0ef";
const AXIS = { fontSize: 11, fill: "#78716c" };

const dateTr = (iso: string) => new Date(iso).toLocaleDateString("tr-TR");

function MiniChart({ title, data, suffix }: { title: string; data: { name: string; value: number; current: boolean }[]; suffix?: string }) {
  return (
    <div className="rounded-xl border border-stone-200 p-3 print:p-1.5">
      <div className="text-xs font-medium text-stone-600">{title}</div>
      <div className="mt-2 h-40 print:h-28">
        <ResponsiveContainer width="100%" height="100%">
          <BarChart data={data} margin={{ top: 16, right: 4, left: -24, bottom: 0 }}>
            <CartesianGrid vertical={false} stroke={GRID} />
            <XAxis dataKey="name" tick={AXIS} axisLine={{ stroke: "#e7e5e4" }} tickLine={false} interval={0} />
            <YAxis domain={[0, 100]} ticks={[0, 25, 50, 75, 100]} tick={{ ...AXIS, fill: "#a8a29e" }} axisLine={false} tickLine={false} />
            <ReTooltip cursor={{ fill: "rgba(96,165,250,0.12)" }} contentStyle={{ borderRadius: 8, border: "1px solid #e7e5e4", fontSize: 12 }}
              formatter={(v: number) => [`${fmt(v, suffix ? 1 : 2)}${suffix ?? ""}`, title]} />
            <Bar dataKey="value" radius={[4, 4, 0, 0]} maxBarSize={44} isAnimationActive={false}
              label={{ position: "top", fontSize: 11, fill: "#57534e", formatter: (v: number) => fmt(v, suffix ? 1 : 2) }}>
              {data.map((x) => <Cell key={x.name} fill={x.current ? BAR_STRONG : BAR} />)}
            </Bar>
          </BarChart>
        </ResponsiveContainer>
      </div>
    </div>
  );
}

function OutcomeCell({ cell, threshold }: { cell: ComparisonCell; threshold: number }) {
  if (cell.status === "Yok") return <span className="text-stone-300">—</span>;
  if (cell.status === "NotMeasured" || cell.rate === null) return <span className="text-xs text-stone-400">Ölçülmedi</span>;
  const low = cell.status === "Ok" && cell.rate < threshold;
  return (
    <div className="min-w-[5.5rem]">
      <div className={`tabular-nums ${low ? "font-medium text-red-600" : ""}`}>
        %{fmt(cell.rate, 1)}{cell.status === "InsufficientData" && <span className="ml-1 text-[10px] text-stone-400">yetersiz veri</span>}
      </div>
      <div className="mt-1 h-1.5 w-full rounded-full bg-stone-100">
        <div className="h-1.5 rounded-full" style={{ width: `${Math.max(0, Math.min(100, cell.rate))}%`, background: low ? LOW : BAR }} />
      </div>
    </div>
  );
}

export default function ComparisonSection({ data }: { data: Comparison }) {
  const terms = data.terms;
  const head = (
    <div>
      <h2>Önceki dönemlerle karşılaştırma</h2>
      <p className="text-xs text-stone-500 print:hidden">
        {data.courseCode} dersinin önceki dönemleri (görüntüleme yetkiniz olanlar) · kesinleşmiş dönemlerde kayıtlı değerler gösterilir.
      </p>
    </div>
  );
  if (terms.length < 2) {
    return (
      <section className="card space-y-2 p-5 print:p-3">
        {head}
        <p className="text-sm text-stone-500">Aynı ders kodunun, görüntüleme yetkinizin bulunduğu ve değerlendirmesi olan önceki dönemi yok.</p>
      </section>
    );
  }

  const avgData = terms.filter((t) => t.average !== null).map((t) => ({ name: t.label, value: t.average!, current: t.isCurrent }));
  const passData = terms.filter((t) => t.passRate !== null).map((t) => ({ name: t.label, value: t.passRate!, current: t.isCurrent }));
  const th = (t: (typeof terms)[number]) => (
    <th key={t.courseId} className="text-right">
      {t.label}
      {t.isCurrent && <span className="ml-1 rounded bg-sky-50 px-1 text-[10px] font-medium text-sky-700">bu dönem</span>}
      {t.finalized && <div className="text-[10px] font-normal text-stone-400">kesinleşti</div>}
    </th>
  );

  return (
    <section className="card space-y-5 p-5 print:space-y-2 print:p-3">
      {head}

      <div className="grid gap-3 md:grid-cols-2 print:grid-cols-2">
        {avgData.length > 0 && <MiniChart title="Dönem puanı ortalaması" data={avgData} />}
        {passData.length > 0 && <MiniChart title="Geçme oranı (%)" data={passData} suffix="%" />}
      </div>

      <div className="overflow-x-auto">
        <table className="table">
          <thead>
            <tr><th>Gösterge</th>{terms.map(th)}</tr>
          </thead>
          <tbody>
            <tr>
              <td>Harf notu verilen öğrenci</td>
              {terms.map((t) => <td key={t.courseId} className="text-right tabular-nums">{t.students || "—"}</td>)}
            </tr>
            <tr>
              <td>Ortalama (dönem puanı)</td>
              {terms.map((t) => <td key={t.courseId} className="text-right tabular-nums">{fmt(t.average)}</td>)}
            </tr>
            <tr>
              <td>Geçme oranı</td>
              {terms.map((t) => <td key={t.courseId} className="text-right tabular-nums">{t.passRate === null ? "—" : `%${fmt(t.passRate, 1)}`}</td>)}
            </tr>
            {data.letterOrder.map((l) => (
              <tr key={l}>
                <td className="text-stone-600">Harf notu {l}</td>
                {terms.map((t) => {
                  const x = t.letters.find((y) => y.letter === l);
                  return (
                    <td key={t.courseId} className={`text-right tabular-nums ${x?.failing ? "text-red-600" : ""}`}>
                      {x ? <>{x.count} <span className="text-xs text-stone-400">(%{fmt(x.rate, 1)})</span></> : "—"}
                    </td>
                  );
                })}
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      {data.outcomes.length > 0 && (
        <div className="overflow-x-auto">
          <h3 className="mb-2 text-sm font-semibold text-stone-800">Öğrenme çıktısı başarıları</h3>
          <table className="table">
            <thead>
              <tr><th>Çıktı</th>{terms.map(th)}</tr>
            </thead>
            <tbody>
              {data.outcomes.map((o) => (
                <tr key={o.code} className={o.changed ? "bg-amber-50/60" : ""}>
                  <td className="max-w-sm align-top">
                    <div className="flex flex-wrap items-center gap-2">
                      <span className="rounded bg-orange-50 px-1.5 py-0.5 font-mono text-xs font-semibold text-orange-700">{o.code}</span>
                      {o.changed && <span className="rounded bg-amber-100 px-1.5 py-0.5 text-[11px] font-medium text-amber-900" title="Açıklaması dönemler arasında farklı">Tanımı değişti</span>}
                    </div>
                    <div className="mt-1 text-xs text-stone-600">{o.description}</div>
                    {o.changeNotes.map((n) => <div key={n} className="mt-0.5 text-[11px] font-medium text-amber-800">{n}</div>)}
                  </td>
                  {o.cells.map((c) => <td key={c.courseId} className="text-right align-top"><div className="inline-block text-left"><OutcomeCell cell={c} threshold={data.outcomeThreshold} /></div></td>)}
                </tr>
              ))}
            </tbody>
          </table>
          <p className="mt-2 text-xs text-stone-500">Başarı hedefi %{fmt(data.outcomeThreshold, 1)} · hedefin altındakiler kırmızı. Aynı çıktının açıklaması dönemler arasında değiştiyse satır işaretlenir; bu satırlar dikkatle yorumlanmalıdır.</p>
        </div>
      )}

      {data.changes.length > 0 && (
        <ul className="space-y-1 rounded-xl border border-amber-200 bg-amber-50/60 px-4 py-3 text-sm text-amber-950">
          {data.changes.map((c, i) => (
            <li key={i}>
              <b>{c.note}</b>: {c.fromTerm} → {c.toTerm}
              {c.toValidFrom && <span className="text-amber-800"> · yeni sürüm yürürlük tarihi {dateTr(c.toValidFrom)}</span>}
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}
