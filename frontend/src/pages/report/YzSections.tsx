// [YZ] Rapor sayfası: öğrenme çıktısı başarısı (nasıl hesaplandı ayrıntısıyla), iyileştirme önerileri ve öğretim elemanının değerlendirmesi.
import { useEffect, useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { Report } from "../../api/types";
import type { OutcomeContribution, Suggestion } from "../../api/yzTypes";
import { useToast } from "../../components/feedback";
import { ErrorDetails } from "../../components/ui";
import { AiDisclaimer } from "../../components/yz";

const BAR = "#60a5fa";
const LOW = "#dc2626";
const fmt = (n: number, d = 1) => n.toLocaleString("tr-TR", { maximumFractionDigits: d });

export function OutcomeSection({ r }: { r: Report }) {
  const [open, setOpen] = useState<string | null>(null);
  const threshold = r.outcomeThreshold ?? 60;
  if (r.outcomes.length === 0) return null;
  return (
    <section className="card p-5">
      <h2>Öğrenme çıktısı başarısı</h2>
      <p className="text-xs text-stone-500">
        Başarı = Σ(soru puanı × ağırlık × soru başarı oranı) / Σ(soru puanı × ağırlık). Başarı hedefi %{fmt(threshold)} · hedefin altındakiler kırmızı
        {r.booklets.length > 1 && " · her kitapçık kendi eşleştirmesiyle hesaplanır"}
      </p>
      <div className="mt-4 space-y-3">
        {r.outcomes.map((o) => {
          const key = `${o.code}-${o.version ?? 1}`;
          const status = o.status ?? "Ok";
          const low = status !== "NotMeasured" && o.successRate < threshold;
          return (
            <div key={key}>
              <div className="grid grid-cols-[3.5rem_minmax(0,1fr)_auto] items-center gap-3">
                <span className="badge justify-center bg-orange-50 text-orange-700">{o.code}</span>
                <div>
                  <div className="text-sm text-stone-800">
                    {o.description}
                    {(o.version ?? 1) > 1 && <span className="ml-2 text-xs text-stone-400">v{o.version}{o.isActive === false && " · eski sürüm"}</span>}
                    {o.version === 1 && o.isActive === false && <span className="ml-2 text-xs text-stone-400">eski sürüm</span>}
                  </div>
                  <div className="mt-1.5 h-1.5 rounded-full bg-stone-100">
                    {status !== "NotMeasured" && <div className="h-1.5 rounded-full" style={{ width: `${Math.min(100, o.successRate)}%`, background: low ? LOW : BAR }} />}
                  </div>
                  <div className="mt-1 flex flex-wrap gap-x-4 text-xs text-stone-500">
                    <span>Ölçen soru: <b className="tabular-nums">{o.measuringQuestions ?? o.questions.length}</b></span>
                    <span>Toplam puan: <b className="tabular-nums">{fmt(o.totalPoints ?? 0, 2)}</b></span>
                    <span>İlişkili öğrenci: <b className="tabular-nums">{o.relatedStudents ?? 0}</b></span>
                    <span className="text-stone-400">
                      Sorular:{" "}
                      {r.booklets.length > 1 && o.bookletQuestions && Object.keys(o.bookletQuestions).length > 0
                        ? Object.entries(o.bookletQuestions).sort().map(([b, qs]) => `${b}: ${qs.join(", ")}`).join("  ·  ")
                        : o.questions.join(", ") || "—"}
                    </span>
                    {(o.details?.length ?? 0) > 0 && (
                      <button className="no-print text-orange-700 hover:underline" onClick={() => setOpen(open === key ? null : key)}>
                        {open === key ? "Hesabı gizle" : "Nasıl hesaplandı?"}
                      </button>
                    )}
                  </div>
                </div>
                <div className="text-right">
                  {status === "NotMeasured" ? <span className="badge bg-stone-100 text-stone-600">Ölçülmedi</span> : (
                    <>
                      <span className={`text-sm font-semibold tabular-nums ${low ? "text-red-600" : "text-stone-900"}`}>%{fmt(o.successRate, 1)}</span>
                      {status === "InsufficientData" && <div className="text-[11px] text-amber-700">Yetersiz veri</div>}
                    </>
                  )}
                </div>
              </div>
              {open === key && o.details && <Breakdown rows={o.details} multi={r.booklets.length > 1} rate={o.successRate} />}
            </div>
          );
        })}
      </div>
    </section>
  );
}

function Breakdown({ rows, multi, rate }: { rows: OutcomeContribution[]; multi: boolean; rate: number }) {
  const sumW = rows.reduce((a, x) => a + x.weightedPoints, 0);
  const sumC = rows.reduce((a, x) => a + x.contribution, 0);
  return (
    <div className="no-print ml-[4.25rem] mt-2 overflow-x-auto rounded-lg border border-stone-200 bg-stone-50/60 p-3">
      <table className="w-full text-xs">
        <thead>
          <tr className="text-left text-stone-500">
            {multi && <th className="py-1 pr-3 font-medium">Kitapçık</th>}
            <th className="py-1 pr-3 font-medium">Soru</th><th className="py-1 pr-3 font-medium">İlişki</th>
            <th className="py-1 pr-3 text-right font-medium">Soru puanı</th><th className="py-1 pr-3 text-right font-medium">Ağırlık</th>
            <th className="py-1 pr-3 text-right font-medium">Soru başarı oranı</th><th className="py-1 text-right font-medium">Katkı (puan)</th>
          </tr>
        </thead>
        <tbody className="tabular-nums text-stone-800">
          {rows.map((x, i) => (
            <tr key={i} className="border-t border-stone-200">
              {multi && <td className="py-1 pr-3">{x.booklet}</td>}
              <td className="py-1 pr-3">S{x.questionNo}</td>
              <td className="py-1 pr-3">{x.relation === 0 ? "Birincil" : "İkincil"}</td>
              <td className="py-1 pr-3 text-right">{fmt(x.questionPoints, 2)}</td>
              <td className="py-1 pr-3 text-right">{fmt(x.weight, 2)}</td>
              <td className="py-1 pr-3 text-right">%{fmt(x.rate, 1)}</td>
              <td className="py-1 text-right">{fmt(x.contribution, 2)} / {fmt(x.weightedPoints, 2)}</td>
            </tr>
          ))}
        </tbody>
        <tfoot>
          <tr className="border-t border-stone-300 font-semibold">
            <td className="py-1" colSpan={multi ? 6 : 5}>Toplam{multi && " (kitapçıklar öğrenci sayısıyla ağırlıklandırılır)"}</td>
            <td className="py-1 text-right">{fmt(sumC, 2)} / {fmt(sumW, 2)} → %{fmt(rate, 1)}</td>
          </tr>
        </tfoot>
      </table>
    </div>
  );
}

// ------------------------------------------------------------------ iyileştirme önerileri

const KIND: Record<string, string> = { konu_tekrari: "Konu tekrarı", ornek_soru: "Örnek soru", soru_ifadesi: "Soru ifadesi", diger: "Diğer" };

export function SuggestionsSection({ r, examId }: { r: Report; examId: number }) {
  const list = r.suggestions ?? [];
  const canWrite = r.canWrite ?? true; // [RAPOR2] salt-okuma: karar/düzenleme düğmeleri gizlenir
  return (
    <section className="card space-y-4 p-5 print:p-3">
      <div>
        <h2>İyileştirme önerileri</h2>
        <p className="text-xs text-stone-500 print:hidden">
          Öneriler gerçek istatistikle doğrulanır{canWrite ? "; kabul edebilir, düzenleyebilir ya da reddedebilirsiniz" : ""}. Kabul/düzenlenenler Excel raporuna yazılır.
        </p>
      </div>
      {list.length === 0 ? (
        <p className="no-print text-sm text-stone-500">Henüz öneri yok.{canWrite && <> "Sınav analizi"ni oluşturduğunuzda öneriler burada görünür.</>}</p>
      ) : (
        <div className="grid gap-3 md:grid-cols-2">{list.map((s) => <SuggestionCard key={s.id} s={s} examId={examId} canWrite={canWrite} />)}</div>
      )}
      {list.length > 0 && <AiDisclaimer />}
      <EvaluationBox examId={examId} initial={r.instructorEvaluation ?? ""} canWrite={canWrite} />
    </section>
  );
}

function SuggestionCard({ s, examId, canWrite }: { s: Suggestion; examId: number; canWrite: boolean }) {
  const qc = useQueryClient();
  const [editing, setEditing] = useState(false);
  const [text, setText] = useState(s.instructorText ?? s.text);
  const decide = useMutation({
    mutationFn: (v: { status: number; text?: string }) => api.put(`/exams/${examId}/suggestions/${s.id}`, { status: v.status, instructorText: v.text ?? null }),
    onSuccess: () => { setEditing(false); qc.invalidateQueries({ queryKey: ["report", String(examId)] }); },
  });
  const tone = s.status === 1 || s.status === 2 ? "border-emerald-200 bg-emerald-50/40" : s.status === 3 ? "border-stone-200 bg-stone-50 opacity-70" : "border-stone-200 bg-white";
  return (
    <div className={`rounded-xl border p-4 ${tone}`}>
      <div className="flex items-center justify-between gap-2">
        <span className="badge bg-orange-50 text-orange-700">{KIND[s.kind] ?? s.kind}</span>
        <span className="text-[11px] text-stone-400">{["Öneri", "Kabul edildi", "Düzenlendi", "Reddedildi"][s.status]}</span>
      </div>
      {editing ? (
        <textarea className="input mt-2 min-h-[4.5rem]" value={text} onChange={(e) => setText(e.target.value)} />
      ) : (
        <p className={`mt-2 text-sm leading-relaxed text-stone-800 ${s.status === 3 ? "line-through" : ""}`}>{s.status === 2 && s.instructorText ? s.instructorText : s.text}</p>
      )}
      <p className="mt-2 text-xs text-stone-500">{s.evidence}{s.note && <span className="ml-1 text-amber-700">· {s.note}</span>}</p>
      {decide.error && <div className="mt-2"><ErrorDetails error={decide.error} /></div>}
      {canWrite && <div className="no-print mt-3 flex flex-wrap gap-2">
        {editing ? (
          <>
            <button className="btn-primary btn-sm" disabled={decide.isPending || !text.trim()} onClick={() => decide.mutate({ status: 2, text })}>Kaydet</button>
            <button className="btn-outline btn-sm" onClick={() => setEditing(false)}>Vazgeç</button>
          </>
        ) : (
          <>
            <button className="btn-outline btn-sm" disabled={decide.isPending || s.status === 1} onClick={() => decide.mutate({ status: 1 })}>Kabul et</button>
            <button className="btn-outline btn-sm" disabled={decide.isPending} onClick={() => setEditing(true)}>Düzenle</button>
            <button className="btn-outline btn-sm text-red-600" disabled={decide.isPending || s.status === 3} onClick={() => decide.mutate({ status: 3 })}>Reddet</button>
            {s.status !== 0 && <button className="btn-outline btn-sm" disabled={decide.isPending} onClick={() => decide.mutate({ status: 0 })}>Geri al</button>}
          </>
        )}
      </div>}
    </div>
  );
}

function EvaluationBox({ examId, initial, canWrite }: { examId: number; initial: string; canWrite: boolean }) {
  const toast = useToast();
  const qc = useQueryClient();
  const [text, setText] = useState(initial);
  useEffect(() => setText(initial), [initial]);
  const save = useMutation({
    mutationFn: () => api.put(`/exams/${examId}/evaluation`, { text }),
    onSuccess: () => { qc.invalidateQueries({ queryKey: ["report", String(examId)] }); toast.success("Değerlendirmeniz kaydedildi."); },
  });
  if (!canWrite) {
    // [RAPOR2] salt-okuma: yalnızca öğretim elemanının yazdığı değerlendirme gösterilir
    return initial ? (
      <div>
        <div className="label">Öğretim elemanının değerlendirmesi</div>
        <p className="whitespace-pre-wrap text-sm text-stone-800">{initial}</p>
      </div>
    ) : null;
  }
  return (
    <div>
      <label className="label" htmlFor="kendi-degerlendirme">Kendi değerlendirmem</label>
      <textarea id="kendi-degerlendirme" className="input min-h-[5rem] print:hidden" maxLength={4000} value={text} onChange={(e) => setText(e.target.value)}
        placeholder="Sınav sonuçlarına ilişkin kendi değerlendirmenizi yazın (Excel raporuna da eklenir)." />
      {initial && <p className="hidden whitespace-pre-wrap text-[10px] print:block">{initial}</p>}
      {save.error && <ErrorDetails error={save.error} />}
      <div className="no-print mt-2 flex justify-end">
        <button className="btn-outline btn-sm" disabled={save.isPending || text === initial} onClick={() => save.mutate()}>Kaydet</button>
      </div>
    </div>
  );
}
