import { useEffect, useState } from "react";

/** active iken her saniye artan geçen süre (sn); active false olunca sıfırlanır. */
export function useElapsed(active: boolean): number {
  const [sec, setSec] = useState(0);
  useEffect(() => {
    if (!active) { setSec(0); return; }
    const start = Date.now();
    setSec(0);
    const t = window.setInterval(() => setSec(Math.floor((Date.now() - start) / 1000)), 1000);
    return () => window.clearInterval(t);
  }, [active]);
  return sec;
}

/** 75 → "1 dk 15 sn" */
export const formatElapsed = (s: number) => (s < 60 ? `${s} sn` : `${Math.floor(s / 60)} dk ${String(s % 60).padStart(2, "0")} sn`);

/** Gemini beklerken gösterilen kutu: dönen simge, mesaj, geçen süre sayacı. */
export function AiWaiting({ active, children, hint }: { active: boolean; children: React.ReactNode; hint?: React.ReactNode }) {
  const sec = useElapsed(active);
  if (!active) return null;
  return (
    <div className="flex items-start gap-3 rounded-xl border border-orange-200 bg-orange-50 px-4 py-3 text-sm text-orange-900" role="status" aria-live="polite">
      <span className="mt-0.5 h-4 w-4 shrink-0 animate-spin rounded-full border-2 border-orange-300 border-t-orange-600" />
      <div className="min-w-0 flex-1">
        <div className="flex flex-wrap items-baseline justify-between gap-x-3">
          <span>{children}</span>
          <span className="tabular-nums font-semibold text-orange-700">{formatElapsed(sec)}</span>
        </div>
        <div className="mt-1 text-xs text-orange-800/80">
          {hint ?? "Yoğunluk ya da kota olursa sistem otomatik olarak yeniden dener veya yedek modele geçer; bu birkaç dakika sürebilir."}
          {sec >= 45 && " Hâlâ çalışıyor, lütfen pencereyi kapatmayın."}
        </div>
      </div>
    </div>
  );
}

/** "Bu işlemde Gemini 3.6 Flash kullanıldı" + varsa deneme notları. */
export function AiModelNote({ model, notes, what = "Bu işlemde" }: { model?: string | null; notes?: string[] | null; what?: string }) {
  if (!model) return null;
  return (
    <div className="rounded-lg border border-stone-200 bg-stone-50 px-3 py-2 text-xs text-stone-600">
      <span>{what} <b className="text-stone-800">{model}</b> modeli kullanıldı.</span>
      {notes && notes.length > 0 && (
        <ul className="mt-1 list-disc space-y-0.5 pl-4 text-stone-500">
          {notes.map((n, i) => <li key={i}>{n}</li>)}
        </ul>
      )}
    </div>
  );
}
