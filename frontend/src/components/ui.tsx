import { useEffect, useState, type DragEvent, type ReactNode } from "react";
import { flushSync } from "react-dom";
import { ApiError } from "../api/client";

/**
 * Sayfa yazdırılırken true döner. Grafikler (Recharts) ekran genişliğine göre çizildiği için
 * yazdırmada kağıt genişliğine göre yeniden çizilmeleri gerekir; "beforeprint" anında eşzamanlı güncellenir.
 */
export function usePrinting() {
  const [printing, setPrinting] = useState(false);
  useEffect(() => {
    const mq = window.matchMedia("print");
    const on = () => flushSync(() => setPrinting(true));
    const off = () => setPrinting(false);
    const change = (e: MediaQueryListEvent) => (e.matches ? on() : off());
    window.addEventListener("beforeprint", on);
    window.addEventListener("afterprint", off);
    mq.addEventListener("change", change);
    return () => {
      window.removeEventListener("beforeprint", on);
      window.removeEventListener("afterprint", off);
      mq.removeEventListener("change", change);
    };
  }, []);
  return printing;
}

export function Logo({ size = 40 }: { size?: number }) {
  return <img src="/selcuk-logo.svg" alt="Selçuk Üniversitesi" width={size} height={size} className="shrink-0" />;
}

export function Spinner({ label = "Yükleniyor…" }: { label?: string }) {
  return (
    <div className="flex items-center gap-3 py-10 text-sm text-stone-500" role="status">
      <span className="h-5 w-5 animate-spin rounded-full border-2 border-stone-300 border-t-orange-500" />
      {label}
    </div>
  );
}

type AlertKind = "error" | "warning" | "success" | "info";
const alertStyles: Record<AlertKind, string> = {
  error: "border-red-200 bg-red-50 text-red-800",
  warning: "border-amber-200 bg-amber-50 text-amber-900",
  success: "border-emerald-200 bg-emerald-50 text-emerald-800",
  info: "border-orange-200 bg-orange-50 text-orange-900",
};
const alertIconPaths: Record<AlertKind, string> = {
  error: "M10 18a8 8 0 1 0 0-16 8 8 0 0 0 0 16Zm-.75-11.5a.75.75 0 0 1 1.5 0v4a.75.75 0 0 1-1.5 0v-4ZM10 14.5a1 1 0 1 0 0-2 1 1 0 0 0 0 2Z",
  warning: "M8.3 3.3a2 2 0 0 1 3.4 0l6 10.4A2 2 0 0 1 16 16.7H4a2 2 0 0 1-1.7-3l6-10.4ZM10 7a.75.75 0 0 0-.75.75v3.5a.75.75 0 0 0 1.5 0v-3.5A.75.75 0 0 0 10 7Zm0 7.5a1 1 0 1 0 0-2 1 1 0 0 0 0 2Z",
  success: "M10 18a8 8 0 1 0 0-16 8 8 0 0 0 0 16Zm3.7-9.3a1 1 0 0 0-1.4-1.4L9 10.6 7.7 9.3a1 1 0 0 0-1.4 1.4l2 2a1 1 0 0 0 1.4 0l4-4Z",
  info: "M10 18a8 8 0 1 0 0-16 8 8 0 0 0 0 16Zm.75-4.5a.75.75 0 0 1-1.5 0v-4a.75.75 0 0 1 1.5 0v4ZM10 7.5a1 1 0 1 1 0-2 1 1 0 0 1 0 2Z",
};

export function Alert({ kind = "info", children }: { kind?: AlertKind; children: ReactNode }) {
  if (!children) return null;
  return (
    <div className={`flex gap-3 rounded-xl border px-4 py-3 text-sm leading-relaxed ${alertStyles[kind]}`} role={kind === "error" ? "alert" : undefined}>
      <svg viewBox="0 0 20 20" fill="currentColor" className="mt-0.5 h-4 w-4 shrink-0 opacity-80"><path fillRule="evenodd" clipRule="evenodd" d={alertIconPaths[kind]} /></svg>
      <div className="flex-1">{children}</div>
    </div>
  );
}

export function ErrorText({ error }: { error: unknown }) {
  if (!error) return null;
  // Sunucu hata kodu ya da teknik ayrıntı verdiyse: mesaj + "Teknik ayrıntı" açılır bölümü
  if (error instanceof ApiError && (error.code || error.detail)) return <ErrorDetails error={error} />;
  const msg = error instanceof Error ? error.message : String(error);
  return <Alert kind="error">{msg}</Alert>;
}

export function Modal({
  open,
  title,
  onClose,
  children,
  footer,
  wide,
}: {
  open: boolean;
  title: string;
  onClose: () => void;
  children: ReactNode;
  footer?: ReactNode;
  wide?: boolean;
}) {
  useEffect(() => {
    if (!open) return;
    const onKey = (e: KeyboardEvent) => e.key === "Escape" && onClose();
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [open, onClose]);

  if (!open) return null;
  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" onMouseDown={onClose}>
      <div
        className={`card flex max-h-[90vh] w-full flex-col ${wide ? "max-w-3xl" : "max-w-lg"}`}
        onMouseDown={(e) => e.stopPropagation()}
        role="dialog"
        aria-modal="true"
        aria-label={title}
      >
        <div className="flex items-center justify-between border-b border-stone-200 px-5 py-3">
          <h2>{title}</h2>
          <button className="rounded p-1 text-stone-500 hover:bg-stone-100" onClick={onClose} aria-label="Kapat">
            ✕
          </button>
        </div>
        <div className="overflow-y-auto px-5 py-4">{children}</div>
        {footer && <div className="flex justify-end gap-2 border-t border-stone-200 px-5 py-3">{footer}</div>}
      </div>
    </div>
  );
}

/** Fareyle üzerine gelince açıklama gösterir. */
export function Tooltip({ text, children }: { text: string; children: ReactNode }) {
  if (!text) return <>{children}</>;
  return (
    <span className="group relative inline-flex cursor-help">
      {children}
      <span className="pointer-events-none absolute bottom-full left-1/2 z-20 mb-2 hidden -translate-x-1/2 whitespace-nowrap rounded-md bg-brand-dark px-2.5 py-1.5 text-xs font-normal normal-case tracking-normal text-white shadow-lg group-hover:block">
        {text}
      </span>
    </span>
  );
}

export function StatTile({ label, value, sub, hint }: { label: string; value: ReactNode; sub?: ReactNode; hint?: string }) {
  return (
    <div className="card px-4 py-3 print:rounded-lg print:px-2.5 print:py-1.5">
      <div className="text-xs font-medium text-stone-500 print:text-[9px]">{label}</div>
      <div className="mt-1 flex items-baseline gap-1 text-xl font-semibold tabular-nums text-stone-900 print:mt-0 print:text-sm">
        {value}
        {sub && <span className="text-sm font-medium text-stone-400">{sub}</span>}
      </div>
      {hint && <div className="mt-0.5 text-xs text-stone-400">{hint}</div>}
    </div>
  );
}

export function PageHeader({ title, subtitle, actions }: { title: ReactNode; subtitle?: ReactNode; actions?: ReactNode }) {
  return (
    <div className="mb-6 flex flex-wrap items-end justify-between gap-4">
      <div>
        <h1>{title}</h1>
        {subtitle && <p className="mt-1 text-sm text-stone-500">{subtitle}</p>}
      </div>
      {actions && <div data-tour="sayfa-islemler" className="flex flex-wrap gap-2">{actions}</div>}
    </div>
  );
}

/** Dosya türüne göre ikon: TXT (gri/mavi belge), XLSX (yeşil tablo). */
export function FileIcon({ name, size = 40 }: { name: string; size?: number }) {
  const ext = name.split(".").pop()?.toLowerCase() ?? "";
  const isSheet = ext === "xlsx" || ext === "xls" || ext === "csv";
  const color = isSheet ? "#16a34a" : "#475569";
  const bg = isSheet ? "#dcfce7" : "#e2e8f0";
  return (
    <svg width={size} height={size} viewBox="0 0 40 40" aria-hidden className="shrink-0">
      <path d="M10 3h14l9 9v23a2 2 0 0 1-2 2H10a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2Z" fill="#fff" stroke={color} strokeWidth="1.6" />
      <path d="M24 3v7a2 2 0 0 0 2 2h7" fill="none" stroke={color} strokeWidth="1.6" />
      {isSheet ? (
        <g stroke={color} strokeWidth="1.3">
          <rect x="12.5" y="17" width="15" height="11" rx="1" fill={bg} />
          <path d="M12.5 20.7h15M12.5 24.3h15M18 17v11" />
        </g>
      ) : (
        <g stroke={color} strokeWidth="1.5" strokeLinecap="round">
          <path d="M13 18h14M13 22h14M13 26h9" />
        </g>
      )}
      <rect x="4" y="27" width="22" height="9" rx="2" fill={color} />
      <text x="15" y="33.6" textAnchor="middle" fontSize="6.5" fontWeight="700" fill="#fff" fontFamily="Inter, sans-serif">
        {isSheet ? "XLSX" : ext.toUpperCase().slice(0, 4) || "TXT"}
      </text>
    </svg>
  );
}

/** Sürükle-bırak destekli dosya seçme kutusu. */
export function FileDrop({
  label,
  accept,
  file,
  onFile,
  hint,
  existing,
}: {
  label: string;
  accept: string;
  file: File | null;
  onFile: (f: File | null) => void;
  hint?: string;
  existing?: string | null;
}) {
  const [over, setOver] = useState(false);
  const exts = accept.split(",").map((a) => a.trim().toLowerCase()).filter((a) => a.startsWith("."));

  const onDrop = (e: DragEvent) => {
    e.preventDefault();
    setOver(false);
    const f = e.dataTransfer.files?.[0];
    if (!f) return;
    if (exts.length && !exts.some((x) => f.name.toLowerCase().endsWith(x))) return;
    onFile(f);
  };

  const shown = file?.name ?? existing ?? null;

  return (
    <label
      onDragOver={(e) => { e.preventDefault(); setOver(true); }}
      onDragLeave={() => setOver(false)}
      onDrop={onDrop}
      className={`group flex cursor-pointer items-center gap-4 rounded-2xl border-2 border-dashed px-5 py-5 transition ${
        over ? "border-orange-400 bg-orange-50" : shown ? "border-stone-200 bg-white hover:border-orange-300" : "border-stone-300 bg-stone-50/50 hover:border-orange-300 hover:bg-orange-50/40"
      }`}
    >
      {shown ? (
        <FileIcon name={shown} size={44} />
      ) : (
        <span className="flex h-11 w-11 shrink-0 items-center justify-center rounded-xl bg-white text-stone-400 shadow-sm ring-1 ring-stone-200 group-hover:text-orange-500">
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-5 w-5">
            <path d="M12 16V4m0 0-4 4m4-4 4 4M4 16v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-2" />
          </svg>
        </span>
      )}
      <span className="min-w-0 flex-1">
        <span className="block text-sm font-semibold text-stone-900">{label}</span>
        {shown ? (
          <span className="mt-0.5 block truncate text-sm text-stone-600">
            {shown}
            <span className={`ml-2 text-xs ${file ? "text-orange-600" : "text-emerald-600"}`}>{file ? "• yüklenmeyi bekliyor" : "• yüklendi"}</span>
          </span>
        ) : (
          <span className="mt-0.5 block text-sm text-stone-500">Sürükleyip bırakın ya da <span className="font-medium text-orange-600">göz atın</span></span>
        )}
        {hint && <span className="mt-0.5 block text-xs text-stone-400">{hint}</span>}
      </span>
      <input
        type="file"
        accept={accept}
        className="hidden"
        onChange={(e) => {
          onFile(e.target.files?.[0] ?? null);
          e.target.value = ""; // aynı dosya tekrar seçilebilsin
        }}
      />
    </label>
  );
}

/** Hata mesajı + kod + açılır teknik ayrıntı (hataların yakalanabilmesi için). */
export function ErrorDetails({ error }: { error: unknown }) {
  const [open, setOpen] = useState(false);
  if (!error) return null;
  const e = error instanceof ApiError ? error : null;
  const msg = error instanceof Error ? error.message : String(error);
  return (
    <div className="rounded-xl border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800" role="alert">
      <div className="font-medium">{msg}</div>
      {(e?.code || e?.detail || e?.status) && (
        <div className="mt-1 text-xs text-red-700/80">
          {e?.code && <span className="mr-2 rounded bg-white/70 px-1.5 py-0.5 font-mono">{e.code}</span>}
          {e?.status ? <span className="mr-2">HTTP {e.status}</span> : null}
          {e?.detail && <button className="underline" onClick={() => setOpen((o) => !o)}>{open ? "Teknik ayrıntıyı gizle" : "Teknik ayrıntı"}</button>}
        </div>
      )}
      {open && e?.detail && <pre className="mt-2 max-h-40 overflow-auto whitespace-pre-wrap rounded-lg bg-white/70 p-2 font-mono text-[11px] text-red-900">{e.detail}</pre>}
    </div>
  );
}

