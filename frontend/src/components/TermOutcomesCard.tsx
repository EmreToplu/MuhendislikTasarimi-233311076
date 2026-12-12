// [RAPOR2] Dönem sonu öğrenme çıktısı başarısı: dersin tamamlanmış sınavlarının çıktı başarılarının puan ağırlıklı birleşimi.
import type { TermReport } from "../api/rapor2Types";
import { fmt } from "../lib/labels";

const BAR = "#60a5fa";
const LOW = "#dc2626";

export default function TermOutcomesCard({ report }: { report: TermReport }) {
  const list = report.outcomes;
  return (
    <section className="card space-y-3 p-5 print:p-3">
      <div>
        <h2>Dönem sonu öğrenme çıktısı başarısı</h2>
        <p className="text-xs text-stone-500 print:hidden">
          Dersin tamamlanmış sınavlarındaki ({report.completedExamCount} / {report.examCount}) çıktı başarılarının, çıktıyı ölçen toplam puanla ağırlıklı birleşimi (her soru, sınavdaki önceliğinden gelen ağırlıkla sayılır).
          Başarı hedefi %{fmt(report.outcomeThreshold, 1)} · hedefin altındakiler kırmızı
          {report.outcomesFromSnapshot && " · kesinleştirme anındaki kayıtlı değerler"}
        </p>
      </div>
      {list.length === 0 ? (
        <p className="text-sm text-stone-500">Bu ders için tanımlı öğrenme çıktısı ya da çıktı eşleştirmesi yok.</p>
      ) : (
        <div className="overflow-x-auto">
          <table className="table">
            <thead>
              <tr>
                <th>Çıktı</th><th>Açıklama</th><th className="text-right">Ölçen sınav</th><th className="text-right">Ölçen soru</th>
                <th className="text-right">Toplam puan</th><th className="text-right">Öğrenci</th><th className="w-48">Başarı</th>
              </tr>
            </thead>
            <tbody>
              {list.map((o) => {
                const measured = o.status !== "NotMeasured" && o.rate !== null;
                return (
                  <tr key={o.code}>
                    <td><span className="rounded bg-orange-50 px-1.5 py-0.5 font-mono text-xs font-semibold text-orange-700">{o.code}</span></td>
                    <td className="max-w-md text-xs text-stone-700">{o.description}</td>
                    <td className="text-right tabular-nums">{measured ? o.examCount : "—"}</td>
                    <td className="text-right tabular-nums">{measured ? o.measuringQuestions : "—"}</td>
                    <td className="text-right tabular-nums">{measured ? fmt(o.totalPoints) : "—"}</td>
                    <td className="text-right tabular-nums">{measured ? o.relatedStudents : "—"}</td>
                    <td>
                      {!measured ? <span className="text-xs text-stone-400">Ölçülmedi</span> : (
                        <div>
                          <div className={`tabular-nums ${o.belowThreshold ? "font-medium text-red-600" : ""}`}>
                            %{fmt(o.rate, 1)}
                            {o.status === "InsufficientData" && <span className="ml-1 text-[10px] text-stone-400">yetersiz veri</span>}
                            {o.belowThreshold && <span className="ml-1 text-[10px]">hedefin altında</span>}
                          </div>
                          <div className="mt-1 h-1.5 w-full rounded-full bg-stone-100">
                            <div className="h-1.5 rounded-full" style={{ width: `${Math.max(0, Math.min(100, o.rate!))}%`, background: o.belowThreshold ? LOW : BAR }} />
                          </div>
                        </div>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}
