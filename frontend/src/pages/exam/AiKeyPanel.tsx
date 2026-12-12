// [YZ] Soru dosyasından YZ ile cevap anahtarı: çoktan seçmelide kitapçıkta işaretli doğru cevaplar ayrıştırılır (soru çözdürülmez);
// önizleme tablosu, düzenlenebilir hücreler, "Anahtarı onayla".
import { useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { AiKeyBooklet, AiKeyParseResult, AiKeySource } from "../../api/yzTypes";
import { AiDisclaimer, AI_DISABLED_TEXT, useAiStatus } from "../../components/yz";
import { Alert, ErrorText } from "../../components/ui";
import { AiWaiting } from "../../components/ai";
import QuestionFilesDrop from "./QuestionFilesDrop";

interface Row { no: number; text: string; correct: string; points: string; unreadable: boolean; reason: string | null; warning: string | null; source: AiKeySource | null }
interface Edit { booklet: string; fileName: string; rows: Row[]; warnings: string[] }

const toEdit = (b: AiKeyBooklet): Edit => ({
  booklet: b.booklet, fileName: b.fileName, warnings: b.warnings,
  rows: b.questions.map((q) => ({
    no: q.no, text: q.text, correct: q.correct ?? "", points: q.points == null ? "" : String(q.points),
    unreadable: q.unreadable, reason: q.reason, warning: q.warning, source: q.source ?? null,
  })),
});

/** Cevabın belgede nasıl belirtildiği: kısa etiket. */
const SOURCE_LABEL: Record<AiKeySource, string> = {
  anahtar_bolumu: "Cevap anahtarı", kalin: "Kalın", alti_cizili: "Altı çizili", vurgu: "Vurgulu",
  renk: "Renkli", isaret: "İşaretli", metin_satiri: "Cevap satırı", eslestirme: "Eşleştirme",
};

export interface AiKeyApplied { booklet: string; answers: string[]; points: (number | null)[] }

export default function AiKeyPanel({ examId, fileCount, multipleChoice, onApprove }: {
  examId: number; fileCount: number; multipleChoice: boolean; onApprove: (b: AiKeyApplied[]) => void;
}) {
  const ai = useAiStatus();
  const [edits, setEdits] = useState<Edit[] | null>(null);
  const [notes, setNotes] = useState<string[]>([]);
  const [active, setActive] = useState(0);

  // Soru dosyaları sunucu belleğinde tutulur (veritabanına yazılmaz); sunucu yeniden başlayınca silinir. Burada yeniden eklenebilir.
  const qc = useQueryClient();
  const [files, setFiles] = useState<File[]>([]);
  const [showDrop, setShowDrop] = useState(false);
  const dropOpen = fileCount === 0 || showDrop;
  const parse = useMutation({
    mutationFn: () => {
      const fd = new FormData();
      files.forEach((f) => fd.append("files", f));
      return api.post<AiKeyParseResult>(`/exams/${examId}/answer-key/ai-parse`, fd);
    },
    onSuccess: (r) => {
      setEdits(r.booklets.map(toEdit)); setNotes(r.notes); setActive(0);
      if (files.length > 0) { setFiles([]); setShowDrop(false); qc.invalidateQueries({ queryKey: ["answer-key", examId] }); }
    },
  });

  const setCell = (bi: number, ri: number, patch: Partial<Row>) =>
    setEdits((p) => p && p.map((b, i) => (i === bi ? { ...b, rows: b.rows.map((r, j) => (j === ri ? { ...r, ...patch } : r)) } : b)));

  const approve = () => {
    if (!edits) return;
    onApprove(edits.map((b) => ({
      booklet: b.booklet,
      answers: b.rows.map((r) => r.correct.trim().toUpperCase()),
      points: b.rows.map((r) => { const n = Number(r.points.replace(",", ".")); return r.points.trim() === "" || !Number.isFinite(n) ? null : n; }),
    })));
    setEdits(null);
  };

  if (!ai.enabled) return <Alert kind="info">{AI_DISABLED_TEXT} Soru dosyasından anahtar çıkarma kullanılamaz; anahtarı elle girin.</Alert>;

  return (
    <div data-tour="yz-anahtar-cikar" className="rounded-2xl border border-orange-200 bg-orange-50/40 p-4">
      <div className="flex flex-wrap items-center gap-3">
        <button className="btn-gold" disabled={(fileCount === 0 && files.length === 0) || parse.isPending} onClick={() => parse.mutate()}
          title={fileCount === 0 && files.length === 0 ? "Önce soru dosyalarını ekleyin" : ""}>
          {parse.isPending
            ? (multipleChoice ? "Cevap anahtarı ayrıştırılıyor…" : "Soru dosyası okunuyor…")
            : (multipleChoice ? "Cevap anahtarını yapay zekâyla ayrıştır" : "Soru dosyasından puanları çıkar (YZ)")}
        </button>
        <span className="text-xs text-stone-500">
          {fileCount === 0
            ? (files.length > 0 ? `${files.length} soru dosyası seçildi.` : "Kayıtlı soru dosyası yok. Dosyalar güvenlik gereği kaydedilmez; sunucu yeniden başlayınca silinir. Aşağıya yeniden ekleyin.")
            : multipleChoice
              ? "Soru dosyasında doğru cevaplar işaretliyse (kalın, altı çizili, vurgulu, renkli ya da sonda cevap anahtarı) yapay zekâ bunları okuyup anahtara aktarır; soruları çözmez."
              : `${fileCount} soru dosyası kayıtlı.`}
        </span>
        {fileCount > 0 && !showDrop && (
          <button type="button" className="text-xs font-medium text-orange-700 hover:underline" onClick={() => setShowDrop(true)}>Başka dosya ekle</button>
        )}
      </div>
      {dropOpen && !parse.isPending && (
        <div className="mt-3">
          <QuestionFilesDrop files={files} onChange={setFiles} optional={false}
            hint={fileCount === 0 ? "1. adımdaki dosyalar silinmiş; anahtarı ayrıştırmak için yeniden ekleyin." : "Eklediğiniz dosya aynı kitapçığın eski dosyasının yerine geçer."} />
        </div>
      )}
      {parse.isPending && multipleChoice && (
        <div className="mt-3"><AiWaiting active hint="Dosya boyutuna göre bir iki dakika sürebilir.">Kitapçıklardaki işaretli cevaplar ve cevap anahtarı bölümleri okunuyor…</AiWaiting></div>
      )}
      <div className="mt-2"><ErrorText error={parse.error} /></div>

      {edits && (
        <div className="mt-4 space-y-3">
          {notes.map((n) => <Alert key={n} kind="info">{n}</Alert>)}
          <div className="flex gap-2">
            {edits.map((b, i) => (
              <button key={b.booklet} onClick={() => setActive(i)}
                className={`rounded-full border px-3 py-1 text-sm ${i === active ? "border-orange-500 bg-orange-500 text-white" : "border-stone-200 bg-white text-stone-600"}`}>
                {b.booklet} Kitapçığı
              </button>
            ))}
          </div>
          {edits[active].warnings.map((w) => <Alert key={w} kind="warning">{w}</Alert>)}
          <div className="max-h-96 overflow-auto rounded-xl border border-stone-200 bg-white">
            <table className="w-full text-sm">
              <thead className="sticky top-0 bg-stone-50 text-left text-stone-500">
                <tr><th className="px-2 py-1.5">No</th><th>Soru</th><th className="w-24">Önerilen cevap</th><th className="w-24">Puan</th><th className="w-8" /></tr>
              </thead>
              <tbody>
                {edits[active].rows.map((r, ri) => (
                  <tr key={r.no} className={`border-t border-stone-100 align-top ${r.unreadable ? "bg-yellow-100" : ""}`}>
                    <td className="px-2 py-1.5 font-semibold text-stone-500">{r.no}</td>
                    <td className="py-1.5 pr-2 text-stone-700">{r.text.length > 160 ? r.text.slice(0, 160) + "…" : r.text}{r.reason && <div className="text-xs text-amber-700">{r.reason}</div>}</td>
                    <td className="py-1"><input className="input h-8 uppercase" value={r.correct} placeholder="—"
                      disabled={!multipleChoice} onChange={(e) => setCell(active, ri, { correct: e.target.value })} />
                      {r.source && <div className="mt-0.5 text-[11px] text-stone-500">{SOURCE_LABEL[r.source] ?? r.source}</div>}</td>
                    <td className="py-1"><input className="input h-8" inputMode="decimal" value={r.points} placeholder="—"
                      onChange={(e) => setCell(active, ri, { points: e.target.value })} /></td>
                    <td className="text-center" title={r.warning ?? r.reason ?? ""}>{(r.unreadable || r.warning || (multipleChoice ? !r.correct : r.points === "")) ? "⚠" : ""}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <AiDisclaimer />
          <div className="flex gap-2">
            <button className="btn-primary" onClick={approve}>Anahtarı onayla</button>
            <button className="btn-outline" onClick={() => setEdits(null)}>Vazgeç</button>
          </div>
        </div>
      )}
    </div>
  );
}
