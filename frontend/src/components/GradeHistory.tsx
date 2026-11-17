// [SINAV] Not değişikliği geçmişi: gerekçe penceresi, geçmiş simgesi ve geçmiş penceresi.
import { useCallback, useRef, useState, type ReactNode } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api/client";
import type { GradeChange } from "../api/sinavTypes";
import { Alert, ErrorText, Modal, Spinner } from "./ui";

/** Alanın okunur adı: "QuestionScore[3]" → "3. soru puanı". */
export function fieldLabel(field: string): string {
  const q = /^QuestionScore\[(\d+)\]$/.exec(field);
  if (q) return `${q[1]}. soru puanı`;
  if (field.startsWith("Project:")) return `Proje: ${field.slice(8)}`;
  switch (field) {
    case "ManualScore": return "Elle düzeltilen puan";
    case "Bonus": return "Öğrenciye özel bonus";
    case "CommonBonus": return "Ortak bonus";
    case "Absent": return "Sınava girmedi (G)";
    default: return field;
  }
}

function valueLabel(field: string, v: string | null): string {
  if (v === null || v === "") return "—";
  if (field === "Absent") return v === "true" ? "Girmedi" : "Girdi";
  return v;
}

const fmtDate = (iso: string) => new Date(iso).toLocaleString("tr-TR", { dateStyle: "short", timeStyle: "short" });

/**
 * Sınav tamamlandıktan sonraki not değişikliklerinde gerekçe sorar: `const [askReason, reasonModal] = useReasonPrompt();`
 * `const reason = await askReason("açıklama")` → metin ya da vazgeçilirse null. Modal'ı sayfada `{reasonModal}` ile çizin.
 */
export function useReasonPrompt(): [(message?: ReactNode) => Promise<string | null>, ReactNode] {
  const [state, setState] = useState<{ message?: ReactNode } | null>(null);
  const [text, setText] = useState("");
  const resolver = useRef<((v: string | null) => void) | null>(null);

  const ask = useCallback((message?: ReactNode) => new Promise<string | null>((resolve) => {
    resolver.current = resolve;
    setText("");
    setState({ message });
  }), []);

  const finish = (v: string | null) => {
    resolver.current?.(v);
    resolver.current = null;
    setState(null);
  };

  const modal = (
    <Modal open={state !== null} title="Değişiklik gerekçesi" onClose={() => finish(null)}
      footer={
        <>
          <button className="btn-outline" onClick={() => finish(null)}>Vazgeç</button>
          <button className="btn-primary" disabled={text.trim().length < 3} onClick={() => finish(text.trim())}>Kaydet</button>
        </>
      }>
      <div className="space-y-3">
        <p className="text-sm text-stone-600">
          Sınav tamamlandığı için not değişikliğinin nedeni kaydedilir. Eski ve yeni değer, kullanıcı, tarih ve gerekçe geçmişte saklanır.
        </p>
        {state?.message && <div className="text-sm">{state.message}</div>}
        <div>
          <label className="label">Gerekçe</label>
          <textarea className="input min-h-[90px]" autoFocus value={text} maxLength={500}
            placeholder="Örn. Öğrenci itirazı üzerine 3. soru yeniden değerlendirildi."
            onChange={(e) => setText(e.target.value)} />
        </div>
      </div>
    </Modal>
  );
  return [ask, modal];
}

/** Öğrenci satırındaki "geçmiş" simgesi. */
export function HistoryButton({ onClick, title = "Not değişikliği geçmişi" }: { onClick: () => void; title?: string }) {
  return (
    <button type="button" onClick={(e) => { e.stopPropagation(); onClick(); }} title={title} aria-label={title}
      className="no-print rounded-md p-1 text-stone-400 transition hover:bg-orange-50 hover:text-orange-600">
      <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.8} strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4" aria-hidden>
        <path d="M3 12a9 9 0 1 0 3-6.7M3 4v5h5M12 7v5l3 2" />
      </svg>
    </button>
  );
}

/** Bir öğrencinin not değişikliği geçmişi (GET /api/exams/{id}/grade-changes?studentNo=). */
export function GradeHistoryModal({ examId, student, onClose }: {
  examId: number;
  student: { studentNo: string; fullName: string } | null;
  onClose: () => void;
}) {
  const q = useQuery({
    queryKey: ["grade-changes", examId, student?.studentNo],
    queryFn: () => api.get<GradeChange[]>(`/exams/${examId}/grade-changes?studentNo=${encodeURIComponent(student!.studentNo)}`),
    enabled: student !== null,
    staleTime: 0,
  });
  return (
    <Modal open={student !== null} wide onClose={onClose}
      title={student ? `Not değişikliği geçmişi · ${student.studentNo} ${student.fullName}` : "Geçmiş"}
      footer={<button className="btn-outline" onClick={onClose}>Kapat</button>}>
      {q.isLoading && <Spinner />}
      <ErrorText error={q.error} />
      {q.data && q.data.length === 0 && <Alert kind="info">Bu öğrenci için kayıtlı bir not değişikliği yok.</Alert>}
      {q.data && q.data.length > 0 && (
        <div className="table-wrap">
          <table className="table">
            <thead><tr><th>Tarih</th><th>Alan</th><th className="text-right">Eski</th><th className="text-right">Yeni</th><th>Kullanıcı</th><th>Gerekçe</th></tr></thead>
            <tbody>
              {q.data.map((c) => (
                <tr key={c.id}>
                  <td className="whitespace-nowrap text-xs text-stone-500">{fmtDate(c.at)}</td>
                  <td className="text-sm">{fieldLabel(c.field)}{!c.studentNo && <span className="ml-1 text-xs text-stone-400">(tüm sınıf)</span>}</td>
                  <td className="text-right tabular-nums text-stone-500">{valueLabel(c.field, c.oldValue)}</td>
                  <td className="text-right font-medium tabular-nums text-stone-900">{valueLabel(c.field, c.newValue)}</td>
                  <td className="text-sm">{c.userName || "—"}</td>
                  <td className="max-w-[16rem] text-sm text-stone-600">{c.reason ?? <span className="text-stone-300">—</span>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </Modal>
  );
}
