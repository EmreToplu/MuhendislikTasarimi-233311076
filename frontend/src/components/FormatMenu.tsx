// [RAPOR2] PDF / Word / Excel indirme menüsü (dönem raporu, bölüm ve fakülte raporu)
import { useEffect, useRef, useState } from "react";
import { download } from "../api/client";
import { errorText, useToast } from "./feedback";

export type ReportExt = "pdf" | "docx" | "xlsx";
const NAMES: Record<ReportExt, string> = { pdf: "PDF", docx: "Word", xlsx: "Excel" };

/** urlFor(ext): "/courses/5/term-report.pdf" gibi, sorgu dizesi dahil adres. fileBase: uzantısız dosya adı. */
export function FormatMenu({ label, urlFor, fileBase, disabled, className = "btn-primary" }: {
  label: string; urlFor: (ext: ReportExt) => string; fileBase: string; disabled?: boolean; className?: string;
}) {
  const toast = useToast();
  const [open, setOpen] = useState(false);
  const [busy, setBusy] = useState<ReportExt | null>(null);
  const box = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return;
    const close = (ev: MouseEvent) => { if (box.current && !box.current.contains(ev.target as Node)) setOpen(false); };
    const key = (ev: KeyboardEvent) => ev.key === "Escape" && setOpen(false);
    document.addEventListener("mousedown", close);
    document.addEventListener("keydown", key);
    return () => { document.removeEventListener("mousedown", close); document.removeEventListener("keydown", key); };
  }, [open]);

  const get = async (ext: ReportExt) => {
    setBusy(ext);
    try {
      await download(urlFor(ext), `${fileBase}.${ext}`);
      setOpen(false);
    } catch (e) {
      toast.error(errorText(e));
    } finally {
      setBusy(null);
    }
  };

  return (
    <div ref={box} className="no-print relative">
      <button className={className} disabled={disabled} onClick={() => setOpen((o) => !o)} aria-haspopup="menu" aria-expanded={open}>
        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4">
          <path d="M12 3v12m0 0 4-4m-4 4-4-4M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-2" />
        </svg>
        {label}
        <svg viewBox="0 0 20 20" fill="currentColor" className={`h-4 w-4 transition ${open ? "rotate-180" : ""}`}><path fillRule="evenodd" clipRule="evenodd" d="M5.2 7.2a.75.75 0 0 1 1.06 0L10 10.94l3.74-3.74a.75.75 0 1 1 1.06 1.06l-4.27 4.27a.75.75 0 0 1-1.06 0L5.2 8.26a.75.75 0 0 1 0-1.06Z" /></svg>
      </button>
      {open && (
        <div role="menu" className="absolute right-0 z-40 mt-2 w-44 rounded-xl border border-stone-200 bg-white p-1.5 shadow-xl shadow-stone-900/10">
          {(["pdf", "docx", "xlsx"] as ReportExt[]).map((x) => (
            <button key={x} role="menuitem" disabled={busy !== null} onClick={() => get(x)}
              className="block w-full rounded-lg px-3 py-2 text-left text-sm text-stone-800 hover:bg-stone-50 disabled:opacity-50">
              {busy === x ? "Hazırlanıyor…" : NAMES[x]}
            </button>
          ))}
        </div>
      )}
    </div>
  );
}
