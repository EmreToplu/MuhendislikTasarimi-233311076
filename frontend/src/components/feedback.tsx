import { createContext, useCallback, useContext, useEffect, useRef, useState, type ReactNode } from "react";

// =====================================================================
// Bildirimler (toast): ekranın orta üstünde, kendiliğinden kaybolur, X ile kapanır
// =====================================================================

type ToastKind = "success" | "info" | "warning" | "error";
interface Toast { id: number; kind: ToastKind; message: ReactNode; duration: number }

interface ToastApi {
  show: (message: ReactNode, opts?: { kind?: ToastKind; duration?: number }) => void;
  success: (message: ReactNode, duration?: number) => void;
  info: (message: ReactNode, duration?: number) => void;
  warning: (message: ReactNode, duration?: number) => void;
  error: (message: ReactNode, duration?: number) => void;
}

const ToastContext = createContext<ToastApi | null>(null);

const toastStyles: Record<ToastKind, { ring: string; icon: string; path: string }> = {
  success: { ring: "text-emerald-600 bg-emerald-50", icon: "", path: "M16.7 5.3a1 1 0 0 1 0 1.4l-7.5 7.5a1 1 0 0 1-1.4 0L3.3 9.7a1 1 0 1 1 1.4-1.4l3.8 3.8 6.8-6.8a1 1 0 0 1 1.4 0Z" },
  info: { ring: "text-orange-600 bg-orange-50", icon: "", path: "M10 2a8 8 0 1 0 0 16 8 8 0 0 0 0-16Zm.75 11.5a.75.75 0 0 1-1.5 0v-4a.75.75 0 0 1 1.5 0v4ZM10 7.5a1 1 0 1 1 0-2 1 1 0 0 1 0 2Z" },
  warning: { ring: "text-amber-600 bg-amber-50", icon: "", path: "M8.3 3.3a2 2 0 0 1 3.4 0l6 10.4A2 2 0 0 1 16 16.7H4a2 2 0 0 1-1.7-3l6-10.4ZM10 7a.75.75 0 0 0-.75.75v3.5a.75.75 0 0 0 1.5 0v-3.5A.75.75 0 0 0 10 7Zm0 7.5a1 1 0 1 0 0-2 1 1 0 0 0 0 2Z" },
  error: { ring: "text-red-600 bg-red-50", icon: "", path: "M10 18a8 8 0 1 0 0-16 8 8 0 0 0 0 16Zm-.75-11.5a.75.75 0 0 1 1.5 0v4a.75.75 0 0 1-1.5 0v-4ZM10 14.5a1 1 0 1 0 0-2 1 1 0 0 0 0 2Z" },
};

function ToastItem({ t, onClose }: { t: Toast; onClose: () => void }) {
  const [leaving, setLeaving] = useState(false);
  const close = useCallback(() => {
    setLeaving(true);
    setTimeout(onClose, 180);
  }, [onClose]);

  useEffect(() => {
    const timer = setTimeout(close, t.duration);
    return () => clearTimeout(timer);
  }, [close, t.duration]);

  const st = toastStyles[t.kind];
  return (
    <div
      role="status"
      className={`pointer-events-auto flex w-full max-w-md items-start gap-3 rounded-xl border border-stone-200 bg-white px-4 py-3 text-sm text-stone-700 shadow-lg shadow-stone-900/10 transition-all duration-200 ${
        leaving ? "-translate-y-2 opacity-0" : "translate-y-0 opacity-100 animate-[toastIn_.2s_ease-out]"
      }`}
    >
      <span className={`mt-px flex h-6 w-6 shrink-0 items-center justify-center rounded-full ${st.ring}`}>
        <svg viewBox="0 0 20 20" fill="currentColor" className="h-4 w-4"><path fillRule="evenodd" clipRule="evenodd" d={st.path} /></svg>
      </span>
      <div className="flex-1 pt-0.5 leading-relaxed">{t.message}</div>
      <button onClick={close} aria-label="Kapat" className="-mr-1 rounded-md p-1 text-stone-400 hover:bg-stone-100 hover:text-stone-600">
        <svg viewBox="0 0 20 20" fill="currentColor" className="h-4 w-4"><path d="M5.3 5.3a1 1 0 0 1 1.4 0L10 8.6l3.3-3.3a1 1 0 1 1 1.4 1.4L11.4 10l3.3 3.3a1 1 0 0 1-1.4 1.4L10 11.4l-3.3 3.3a1 1 0 0 1-1.4-1.4L8.6 10 5.3 6.7a1 1 0 0 1 0-1.4Z" /></svg>
      </button>
    </div>
  );
}

// =====================================================================
// Onay penceresi: await confirm({ ... }) → true / false
// =====================================================================

interface ConfirmOptions {
  title: string;
  message: ReactNode;
  confirmText?: string;
  cancelText?: string;
  tone?: "default" | "danger";
}
type ConfirmFn = (opts: ConfirmOptions) => Promise<boolean>;
const ConfirmContext = createContext<ConfirmFn | null>(null);

export function FeedbackProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<Toast[]>([]);
  const nextId = useRef(1);

  const show = useCallback((message: ReactNode, opts?: { kind?: ToastKind; duration?: number }) => {
    const id = nextId.current++;
    setToasts((ts) => [...ts.slice(-2), { id, message, kind: opts?.kind ?? "success", duration: opts?.duration ?? 3000 }]);
  }, []);

  const api = useRef<ToastApi>({
    show,
    success: (m, d) => show(m, { kind: "success", duration: d }),
    info: (m, d) => show(m, { kind: "info", duration: d }),
    warning: (m, d) => show(m, { kind: "warning", duration: d ?? 5000 }),
    error: (m, d) => show(m, { kind: "error", duration: d ?? 5000 }),
  }).current;

  const [dialog, setDialog] = useState<(ConfirmOptions & { resolve: (v: boolean) => void }) | null>(null);
  const confirm = useCallback<ConfirmFn>((opts) => new Promise((resolve) => setDialog({ ...opts, resolve })), []);
  const answer = (v: boolean) => {
    dialog?.resolve(v);
    setDialog(null);
  };

  useEffect(() => {
    if (!dialog) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape") answer(false);
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  });

  return (
    <ToastContext.Provider value={api}>
      <ConfirmContext.Provider value={confirm}>
        {children}

        <div className="pointer-events-none fixed inset-x-0 top-4 z-[60] flex flex-col items-center gap-2 px-4">
          {toasts.map((t) => (
            <ToastItem key={t.id} t={t} onClose={() => setToasts((ts) => ts.filter((x) => x.id !== t.id))} />
          ))}
        </div>

        {dialog && (
          <div className="fixed inset-0 z-[55] flex items-center justify-center bg-stone-900/30 p-4 backdrop-blur-[2px]" onMouseDown={() => answer(false)}>
            <div className="w-full max-w-md rounded-2xl bg-white p-6 shadow-xl" onMouseDown={(e) => e.stopPropagation()} role="alertdialog" aria-modal="true">
              <h2 className="text-lg">{dialog.title}</h2>
              <div className="mt-2 text-sm leading-relaxed text-stone-600">{dialog.message}</div>
              <div className="mt-6 flex justify-end gap-2">
                <button className="btn-outline" onClick={() => answer(false)}>{dialog.cancelText ?? "Vazgeç"}</button>
                <button autoFocus className={dialog.tone === "danger" ? "btn bg-red-600 text-white hover:bg-red-700" : "btn-primary"} onClick={() => answer(true)}>
                  {dialog.confirmText ?? "Devam et"}
                </button>
              </div>
            </div>
          </div>
        )}
      </ConfirmContext.Provider>
    </ToastContext.Provider>
  );
}

export function useToast() {
  const ctx = useContext(ToastContext);
  if (!ctx) throw new Error("useToast, FeedbackProvider içinde kullanılmalı");
  return ctx;
}

export function useConfirm() {
  const ctx = useContext(ConfirmContext);
  if (!ctx) throw new Error("useConfirm, FeedbackProvider içinde kullanılmalı");
  return ctx;
}

/** Hata nesnesinden kullanıcıya gösterilecek mesaj. */
export const errorText = (e: unknown) => (e instanceof Error ? e.message : String(e));
