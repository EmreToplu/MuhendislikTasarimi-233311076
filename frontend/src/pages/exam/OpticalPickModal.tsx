// [SINAV] 2. adım "Optikten seç" penceresi (tasarım A): optik dosyanın satırları ham hâliyle listelenir; otomatik bulunan cevap
// anahtarı satırları önceden seçilidir (açık turuncu). Kullanıcı satırları gözle doğrular, gerekirse başka bir satırı seçer.
// Tüm kitapçıklar tek pencerede: tıklanan satır kendi kitapçığının (satırdaki kitapçık harfi) anahtarı olur.
import { useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { BookletKey } from "../../api/types";
import { ErrorText, Modal, Spinner } from "../../components/ui";

interface OpticalLine { lineNo: number; studentNo: string; name: string; examType: string; booklet: string; answers: string; isAnswerKey: boolean }
const BOOKLETS = ["A", "B", "C", "D"];
const bookletOf = (l: OpticalLine) => (BOOKLETS.includes(l.booklet) ? l.booklet : "A");

export default function OpticalPickModal({ examId, onApply, onClose }: { examId: number; onApply: (keys: BookletKey[]) => void; onClose: () => void }) {
  const q = useQuery({ queryKey: ["optical-lines", examId], queryFn: () => api.get<OpticalLine[]>(`/exams/${examId}/optical-lines`) });
  const lines = q.data ?? [];
  const [picked, setPicked] = useState<Record<string, number> | null>(null);
  // Başlangıç seçimi: otomatik bulunan anahtar satırları (kitapçık başına ilki)
  const initial = useMemo(() => {
    const m: Record<string, number> = {};
    lines.filter((l) => l.isAnswerKey).forEach((l) => { const b = bookletOf(l); if (!(b in m)) m[b] = l.lineNo; });
    return m;
  }, [lines]);
  const sel = picked ?? initial;
  const [search, setSearch] = useState("");
  const needle = search.trim().toLocaleLowerCase("tr");
  const shown = needle ? lines.filter((l) => `${l.studentNo} ${l.name}`.toLocaleLowerCase("tr").includes(needle)) : lines;
  const selectedBooklet = (l: OpticalLine) => Object.entries(sel).find(([, n]) => n === l.lineNo)?.[0];

  const toggle = (l: OpticalLine) => {
    const b = bookletOf(l);
    const n = { ...sel };
    if (n[b] === l.lineNo) delete n[b];
    else n[b] = l.lineNo;
    setPicked(n);
  };
  const chosen = BOOKLETS.filter((b) => b in sel);
  const apply = () => {
    const byNo = new Map(lines.map((l) => [l.lineNo, l]));
    onApply(chosen.map((b) => ({ booklet: b, answers: (byNo.get(sel[b])?.answers ?? "").split("").map((c) => (c.trim() ? c : "")) })));
  };
  const maxLen = Math.max(0, ...lines.map((l) => l.answers.length));

  return (
    <Modal open wide title="Cevap anahtarı satırını seçin" onClose={onClose}
      footer={<>
        <span className="mr-auto text-sm text-stone-600">
          {chosen.length === 0 ? "Henüz satır seçilmedi." : chosen.map((b) => `${b}: ${lines.findIndex((l) => l.lineNo === sel[b]) + 1}. satır`).join(" · ")}
        </span>
        <button className="btn-outline" onClick={onClose}>Vazgeç</button>
        <button className="btn-primary" disabled={chosen.length === 0} onClick={apply}>Seçilenleri anahtar yap</button>
      </>}>
      <div className="space-y-3">
        <p className="text-sm text-stone-600">
          Otomatik bulunan cevap anahtarı satırları açık turuncu ve seçili. Cevapları gözle kontrol edin; doğru değilse başka bir satıra tıklayın.
          Tıkladığınız satır, satırdaki kitapçığın (A, B …) anahtarı olur; seçili satıra yeniden tıklamak seçimi kaldırır.
        </p>
        <input className="input" placeholder="Öğrenci no ya da ad ara…" value={search} onChange={(e) => setSearch(e.target.value)} />
        {q.isLoading ? <Spinner /> : q.error ? <ErrorText error={q.error} /> : (
          // Liste pencereye sığacak kadar uzun (pencere en çok ekranın %90'ı; başlık, açıklama, arama ve alt çubuk ≈ 22rem),
          // böylece yalnızca listede tek kaydırma çubuğu olur
          <div className="max-h-[max(12rem,calc(90vh-22rem))] overflow-auto rounded-lg border border-stone-200">
            <table className="w-full border-collapse font-mono text-xs">
              <thead className="sticky top-0 bg-stone-50 text-left font-sans text-stone-500">
                <tr>
                  <th className="px-2 py-1.5 text-right font-medium">#</th>
                  <th className="px-2 py-1.5 font-medium">Öğrenci no</th>
                  <th className="px-2 py-1.5 font-medium">Ad soyad</th>
                  <th className="px-2 py-1.5 font-medium">Tür</th>
                  <th className="px-2 py-1.5 font-medium">Kit.</th>
                  <th className="px-2 py-1.5 font-medium">Cevaplar ({maxLen})</th>
                  <th className="px-2 py-1.5" />
                </tr>
              </thead>
              <tbody>
                {shown.map((l) => {
                  const sb = selectedBooklet(l);
                  return (
                    <tr key={l.lineNo} onClick={() => toggle(l)}
                      className={`h-7 cursor-pointer border-t border-stone-100 ${sb ? "bg-orange-100 text-orange-950" : "hover:bg-stone-50"}`}>
                      <td className="px-2 text-right text-stone-400">{lines.indexOf(l) + 1}</td>
                      <td className="whitespace-nowrap px-2">{l.studentNo}</td>
                      <td className="max-w-[14rem] truncate whitespace-nowrap px-2 font-sans" title={l.name}>{l.name}</td>
                      <td className="px-2">{l.examType}</td>
                      <td className="px-2">{l.booklet || "—"}</td>
                      <td className="whitespace-pre px-2 tracking-wider">{l.answers.replace(/ /g, "·")}</td>
                      <td className="whitespace-nowrap px-2 text-right font-sans">
                        {sb ? <span className="badge bg-orange-500 text-white">{sb} anahtarı</span>
                          : l.isAnswerKey ? <span className="text-stone-400">otomatik</span> : null}
                      </td>
                    </tr>
                  );
                })}
                {shown.length === 0 && <tr><td colSpan={7} className="py-6 text-center font-sans text-stone-500">Satır bulunamadı.</td></tr>}
              </tbody>
            </table>
          </div>
        )}
        <p className="text-xs text-stone-500">Boş işaretlenen sorular "·" ile gösterilir; anahtarda boş kalır.</p>
      </div>
    </Modal>
  );
}
