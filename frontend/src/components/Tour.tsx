import { createContext, useCallback, useContext, useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { createPortal } from "react-dom";
import { TOURS, type TourStep } from "../lib/tours";

/**
 * "Nasıl kullanılır?" turu. Sayfa kendi turunu `usePageTour("dekanlik.bolum")` ile bildirir; üst çubuktaki düğme
 * o turu başlatır. Her adım `data-tour="…"` işaretli öğeyi vurgular (çevresi karartılır), yanında kısa bir açıklama
 * kutusu çıkar. Hedefi sayfada olmayan adım atlanır; hedefsiz adım ekranın ortasında gösterilir.
 * Klavye: → / Enter ileri, ← geri, Esc kapat. Tur kullanıcı istemedikçe açılmaz.
 */

type Ctx = { tourId: string | null; setTourId: (id: string | null) => void; start: () => void; seen: boolean };
const TourCtx = createContext<Ctx>({ tourId: null, setTourId: () => {}, start: () => {}, seen: true });

const seenKey = (id: string) => `sd_tour_seen_${id}`;
const wasSeen = (id: string) => { try { return localStorage.getItem(seenKey(id)) === "1"; } catch { return true; } };
const markSeen = (id: string) => { try { localStorage.setItem(seenKey(id), "1"); } catch { /* tarayıcı depolaması kapalı olabilir */ } };

export function TourProvider({ children }: { children: ReactNode }) {
  const [tourId, setTourId] = useState<string | null>(null);
  const [running, setRunning] = useState<string | null>(null);
  const [seenTick, setSeenTick] = useState(0);
  const start = useCallback(() => { if (tourId && TOURS[tourId]) setRunning(tourId); }, [tourId]);
  const close = useCallback(() => {
    if (running) { markSeen(running); setSeenTick((t) => t + 1); }
    setRunning(null);
  }, [running]);
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const seen = useMemo(() => (tourId ? wasSeen(tourId) : true), [tourId, seenTick]);
  const value = useMemo(() => ({ tourId, setTourId, start, seen }), [tourId, start, seen]);
  return (
    <TourCtx.Provider value={value}>
      {children}
      {running && <TourOverlay key={running} steps={TOURS[running].steps} title={TOURS[running].title} onClose={close} />}
    </TourCtx.Provider>
  );
}

/** Sayfanın turunu bildirir (sayfa kapanınca kaldırılır). */
export function usePageTour(id: string | null) {
  const { setTourId } = useContext(TourCtx);
  useEffect(() => {
    setTourId(id);
    return () => setTourId(null);
  }, [id, setTourId]);
}

/** Üst çubuktaki "Nasıl kullanılır?" düğmesi; sayfanın turu yoksa görünmez. İlk kez görülen sayfada küçük turuncu nokta. */
export function TourButton() {
  const { tourId, start, seen } = useContext(TourCtx);
  if (!tourId || !TOURS[tourId]) return null;
  return (
    <button onClick={start} title="Bu sayfanın kısa tanıtımı"
      className="relative inline-flex items-center gap-1.5 rounded-lg border border-stone-200 bg-white px-3 py-1.5 text-sm font-medium text-stone-700 transition hover:border-orange-300 hover:bg-orange-50 hover:text-orange-700">
      <svg viewBox="0 0 20 20" fill="currentColor" className="h-4 w-4 text-orange-500" aria-hidden="true">
        <path fillRule="evenodd" clipRule="evenodd" d="M18 10a8 8 0 1 1-16 0 8 8 0 0 1 16 0ZM8.94 6.94a.75.75 0 1 1-1.06-1.06 3 3 0 1 1 2.87 5.01.25.25 0 0 0-.19.24v.37a.75.75 0 0 1-1.5 0v-.37c0-.81.55-1.5 1.3-1.71A1.5 1.5 0 1 0 8.94 6.94ZM10 15a1 1 0 1 0 0-2 1 1 0 0 0 0 2Z" />
      </svg>
      Nasıl kullanılır?
      {!seen && <span className="absolute -right-1 -top-1 h-2.5 w-2.5 animate-pulse rounded-full bg-orange-500 ring-2 ring-white" aria-label="Bu sayfanın tanıtımı henüz izlenmedi" />}
    </button>
  );
}

type Rect = { top: number; left: number; width: number; height: number };
const PAD = 6;           // vurgunun öğeden taşma payı
const GAP = 14;          // vurgu ile açıklama kutusu arası
const CARD_W = 340;

function findTarget(key?: string): HTMLElement | null {
  if (!key) return null;
  const all = Array.from(document.querySelectorAll<HTMLElement>(`[data-tour="${key}"]`));
  // görünür olan ilk öğe (gizli menü, kapalı panel vb. atlanır)
  return all.find((el) => { const r = el.getBoundingClientRect(); return r.width > 0 && r.height > 0; }) ?? null;
}

function TourOverlay({ steps: allSteps, title, onClose }: { steps: TourStep[]; title: string; onClose: () => void }) {
  // Hedefi sayfada bulunmayan adımlar atlanır (ör. henüz giriş yoksa "Girişe devam et" düğmesi)
  const steps = useMemo(() => allSteps.filter((s) => !s.target || findTarget(s.target)), [allSteps]);
  const [i, setI] = useState(0);
  const [rect, setRect] = useState<Rect | null>(null);
  const [card, setCard] = useState<{ w: number; h: number }>({ w: CARD_W, h: 160 });
  const cardRef = useRef<HTMLDivElement>(null);
  const step = steps[i];
  const last = i === steps.length - 1;

  const next = useCallback(() => (last ? onClose() : setI((x) => x + 1)), [last, onClose]);
  const back = useCallback(() => setI((x) => Math.max(0, x - 1)), []);

  // Hedefi görünür alana getir, sonra konumunu sürekli izle (kaydırma, boyut, düzen değişiklikleri)
  useEffect(() => {
    const el = findTarget(step?.target);
    if (el) {
      const r = el.getBoundingClientRect();
      if (r.top < 80 || r.bottom > window.innerHeight - 20) el.scrollIntoView({ block: "center", behavior: "smooth" });
    }
    let raf = 0;
    const tick = () => {
      const t = findTarget(step?.target);
      if (t) {
        const r = t.getBoundingClientRect();
        setRect((p) => (p && p.top === r.top && p.left === r.left && p.width === r.width && p.height === r.height ? p : { top: r.top, left: r.left, width: r.width, height: r.height }));
      } else setRect(null);
      raf = requestAnimationFrame(tick);
    };
    tick();
    return () => cancelAnimationFrame(raf);
  }, [step?.target]);

  useLayoutEffect(() => {
    const c = cardRef.current;
    if (c) setCard({ w: c.offsetWidth, h: c.offsetHeight });
    c?.focus();
  }, [i]);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape") { e.preventDefault(); onClose(); }
      else if (e.key === "ArrowRight" || e.key === "Enter") { e.preventDefault(); next(); }
      else if (e.key === "ArrowLeft") { e.preventDefault(); back(); }
    };
    window.addEventListener("keydown", onKey, true);
    return () => window.removeEventListener("keydown", onKey, true);
  }, [next, back, onClose]);

  if (!step) return null;

  // Açıklama kutusunun yeri: altta yer varsa alta, yoksa üste; ikisi de olmazsa yana. Ekran dışına taşmaz.
  const vw = window.innerWidth, vh = window.innerHeight;
  let pos: { top: number; left: number }, side: "top" | "bottom" | "left" | "right" | "center" = "center";
  if (rect) {
    const hole = { top: rect.top - PAD, left: rect.left - PAD, bottom: rect.top + rect.height + PAD, right: rect.left + rect.width + PAD };
    const cx = Math.min(Math.max(rect.left + rect.width / 2 - card.w / 2, 12), vw - card.w - 12);
    if (vh - hole.bottom >= card.h + GAP + 12) { side = "bottom"; pos = { top: hole.bottom + GAP, left: cx }; }
    else if (hole.top >= card.h + GAP + 12) { side = "top"; pos = { top: hole.top - GAP - card.h, left: cx }; }
    else if (vw - hole.right >= card.w + GAP + 12) { side = "right"; pos = { top: Math.min(Math.max(rect.top, 12), vh - card.h - 12), left: hole.right + GAP }; }
    else if (hole.left >= card.w + GAP + 12) { side = "left"; pos = { top: Math.min(Math.max(rect.top, 12), vh - card.h - 12), left: hole.left - GAP - card.w }; }
    else { side = "center"; pos = { top: vh - card.h - 16, left: (vw - card.w) / 2 }; }
  } else pos = { top: (vh - card.h) / 2, left: (vw - card.w) / 2 };

  // Ok: kutunun hedefe bakan kenarında, hedefin ortasına hizalı
  const arrow = rect && side !== "center" ? (side === "bottom" || side === "top"
    ? { left: Math.min(Math.max(rect.left + rect.width / 2 - pos.left - 7, 16), card.w - 30), [side === "bottom" ? "top" : "bottom"]: -7 }
    : { top: Math.min(Math.max(rect.top + rect.height / 2 - pos.top - 7, 16), card.h - 30), [side === "right" ? "left" : "right"]: -7 }) : null;

  return createPortal(
    <div className="no-print fixed inset-0 z-[70]" aria-hidden={false}>
      {/* Karartma: vurgulanan öğenin çevresinde delik bırakan gölge; tıklamalar sayfaya geçmez */}
      <div className="absolute inset-0" onClick={(e) => e.stopPropagation()} />
      {rect ? (
        <div className="pointer-events-none absolute rounded-xl ring-2 ring-orange-500 transition-all duration-300 ease-out"
          style={{ top: rect.top - PAD, left: rect.left - PAD, width: rect.width + PAD * 2, height: rect.height + PAD * 2,
            boxShadow: "0 0 0 9999px rgba(28,25,23,0.55), 0 0 0 6px rgba(249,115,22,0.18)" }} />
      ) : <div className="pointer-events-none absolute inset-0 bg-stone-900/55" />}

      <div ref={cardRef} tabIndex={-1} role="dialog" aria-modal="true" aria-labelledby="tour-title" aria-describedby="tour-text"
        className="absolute rounded-2xl bg-white p-4 shadow-2xl outline-none ring-1 ring-stone-200 transition-[top,left] duration-300 ease-out"
        style={{ top: pos.top, left: pos.left, width: Math.min(CARD_W, vw - 24) }}>
        {arrow && <span className="absolute h-3.5 w-3.5 rotate-45 bg-white" style={arrow} aria-hidden="true" />}
        <div className="flex items-start justify-between gap-3">
          <div>
            <div className="text-[11px] font-semibold uppercase tracking-wide text-orange-600">{title}</div>
            <h3 id="tour-title" className="mt-0.5 text-base font-semibold text-stone-900">{step.title}</h3>
          </div>
          <button onClick={onClose} className="-mr-1 -mt-1 rounded-lg p-1 text-stone-400 hover:bg-stone-100 hover:text-stone-700" aria-label="Tanıtımı kapat" title="Kapat (Esc)">
            <svg viewBox="0 0 20 20" fill="currentColor" className="h-4 w-4"><path d="M6.28 5.22a.75.75 0 0 0-1.06 1.06L8.94 10l-3.72 3.72a.75.75 0 1 0 1.06 1.06L10 11.06l3.72 3.72a.75.75 0 1 0 1.06-1.06L11.06 10l3.72-3.72a.75.75 0 0 0-1.06-1.06L10 8.94 6.28 5.22Z" /></svg>
          </button>
        </div>
        <p id="tour-text" aria-live="polite" className="mt-1.5 text-sm leading-relaxed text-stone-600">{step.text}</p>
        <div className="mt-4 flex items-center gap-3">
          <div className="flex gap-1" aria-label={`Adım ${i + 1} / ${steps.length}`}>
            {steps.map((_, k) => <span key={k} className={`h-1.5 rounded-full transition-all ${k === i ? "w-4 bg-orange-500" : "w-1.5 bg-stone-300"}`} />)}
          </div>
          <span className="text-xs tabular-nums text-stone-400">{i + 1}/{steps.length}</span>
          <div className="ml-auto flex gap-2">
            {i > 0 && <button className="btn-outline btn-sm" onClick={back}>Geri</button>}
            <button className="btn-primary btn-sm" onClick={next}>{last ? "Bitir" : "İleri"}</button>
          </div>
        </div>
      </div>
    </div>,
    document.body,
  );
}
