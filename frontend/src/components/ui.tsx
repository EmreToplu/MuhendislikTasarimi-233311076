import { useEffect, type ReactNode } from "react";

export function Logo({ size = 40 }: { size?: number }) {
  return <img src="/selcuk-logo.svg" alt="Selçuk Üniversitesi" width={size} height={size} className="shrink-0" />;
}

export function Spinner({ label = "Yükleniyor…" }: { label?: string }) {
  return (
    <div className="flex items-center gap-3 py-10 text-sm text-stone-500" role="status">
      <span className="h-5 w-5 animate-spin rounded-full border-2 border-stone-300 border-t-brand-goldDark" />
      {label}
    </div>
  );
}

type AlertKind = "error" | "warning" | "success" | "info";
const alertStyles: Record<AlertKind, string> = {
  error: "border-red-200 bg-red-50 text-red-800",
  warning: "border-amber-300 bg-amber-50 text-amber-900",
  success: "border-emerald-200 bg-emerald-50 text-emerald-800",
  info: "border-sky-200 bg-sky-50 text-sky-900",
};
const alertIcons: Record<AlertKind, string> = { error: "✕", warning: "⚠", success: "✓", info: "i" };

export function Alert({ kind = "info", children }: { kind?: AlertKind; children: ReactNode }) {
  if (!children) return null;
  return (
    <div className={`flex gap-3 rounded-lg border px-4 py-3 text-sm ${alertStyles[kind]}`} role={kind === "error" ? "alert" : undefined}>
      <span className="font-bold">{alertIcons[kind]}</span>
      <div className="flex-1">{children}</div>
    </div>
  );
}

export function ErrorText({ error }: { error: unknown }) {
  if (!error) return null;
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

export function StatTile({ label, value, hint }: { label: string; value: ReactNode; hint?: string }) {
  return (
    <div className="card px-4 py-3">
      <div className="text-xs font-medium uppercase tracking-wide text-stone-500">{label}</div>
      <div className="mt-1 text-2xl font-semibold tabular-nums text-brand-dark">{value}</div>
      {hint && <div className="mt-0.5 text-xs text-stone-500">{hint}</div>}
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
      {actions && <div className="flex flex-wrap gap-2">{actions}</div>}
    </div>
  );
}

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
  return (
    <label className="card flex cursor-pointer flex-col items-center justify-center gap-2 border-2 border-dashed border-stone-300 px-4 py-8 text-center hover:border-brand-goldDark hover:bg-brand-goldSoft/40">
      <span className="text-3xl">{file ? "📄" : "⬆"}</span>
      <span className="font-medium text-brand-dark">{label}</span>
      {file ? (
        <span className="text-sm text-emerald-700">{file.name}</span>
      ) : existing ? (
        <span className="text-sm text-stone-500">Yüklü: {existing} (değiştirmek için tıklayın)</span>
      ) : (
        <span className="text-sm text-stone-500">{hint}</span>
      )}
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
