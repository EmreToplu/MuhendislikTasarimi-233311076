// [ROLLER] Sol dikey menü (tasarım B): başlıklı gruplar, seçili öğe turuncu dolgulu, panel tamamen kapanabilir.
// Layout sol tarafta bir yer açar; sayfa menüsünü oraya portal ile çizer. Aç/kapa düğmesi üst çubukta, durum tarayıcıda hatırlanır.
// Panel açıkken de kapalıyken de sayfa içeriği kalan alanda ortalanır.
import { createContext, useContext, useEffect, useState, type ReactNode } from "react";
import { createPortal } from "react-dom";

interface SideNavCtx {
  slot: HTMLElement | null;
  open: boolean;
  setOpen: (v: boolean) => void;
  register: () => () => void;
}
const Ctx = createContext<SideNavCtx | null>(null);
const KEY = "sd_side_nav_open";

/** Layout: menüyü kullanan sayfa varken sol panel yerini ve üst çubuktaki düğmeyi yönetir. */
export function useSideNavHost() {
  const [slot, setSlot] = useState<HTMLElement | null>(null);
  const [users, setUsers] = useState(0);
  const [open, setOpenState] = useState<boolean>(() => {
    try { return localStorage.getItem(KEY) !== "0"; } catch { return true; }
  });
  const setOpen = (v: boolean) => {
    setOpenState(v);
    try { localStorage.setItem(KEY, v ? "1" : "0"); } catch { /* yoksay */ }
  };
  const register = () => { setUsers((n) => n + 1); return () => setUsers((n) => n - 1); };
  return { ctx: { slot, open, setOpen, register } as SideNavCtx, setSlot, active: users > 0, open, setOpen, Provider: Ctx.Provider };
}

export interface SideNavItem { id: string; title: string; icon: IconName; badge?: ReactNode; tour?: string }
export interface SideNavGroup { title: string; items: SideNavItem[] }

/** Sayfa: menüyü sol panele çizer. */
export function SideNav({ groups, active, onSelect }: { groups: SideNavGroup[]; active: string; onSelect: (id: string) => void }) {
  const c = useContext(Ctx);
  useEffect(() => c?.register(), []); // eslint-disable-line react-hooks/exhaustive-deps
  if (!c?.slot) return null;
  return createPortal(
    <nav className="w-64 space-y-5 px-3 py-5" aria-label="Sayfa menüsü">
      {groups.map((g) => (
        <div key={g.title}>
          <div className="px-3 pb-1.5 text-xs font-medium text-stone-400">{g.title}</div>
          <div className="space-y-0.5">
            {g.items.map((it) => {
              const on = it.id === active;
              return (
                <button key={it.id} data-tour={it.tour} onClick={() => onSelect(it.id)} aria-current={on ? "page" : undefined}
                  className={`flex w-full items-center gap-3 rounded-lg px-3 py-2 text-left text-sm transition ${
                    on ? "bg-orange-500 font-medium text-white shadow-sm" : "text-stone-600 hover:bg-stone-100 hover:text-stone-900"
                  }`}>
                  <Icon name={it.icon} className={`h-[18px] w-[18px] shrink-0 ${on ? "text-white" : "text-stone-400"}`} />
                  <span className="flex-1 leading-snug">{it.title}</span>
                  {it.badge}
                </button>
              );
            })}
          </div>
        </div>
      ))}
    </nav>,
    c.slot,
  );
}

/** Seçili bölümü adres çubuğunda (?s=) ve tarayıcıda tutar; geçersiz değerde ilk öğeye düşer. */
export function useSideNavSelection(storageKey: string, ids: string[]) {
  const read = () => {
    const q = new URLSearchParams(window.location.search).get("s");
    if (q && ids.includes(q)) return q;
    try { const v = localStorage.getItem(storageKey); if (v && ids.includes(v)) return v; } catch { /* yoksay */ }
    return ids[0];
  };
  const [sel, setSel] = useState<string>(read);
  const select = (id: string) => {
    setSel(id);
    try { localStorage.setItem(storageKey, id); } catch { /* yoksay */ }
    const u = new URL(window.location.href);
    u.searchParams.set("s", id);
    window.history.replaceState(window.history.state, "", u.toString());
    window.scrollTo({ top: 0 });
  };
  return [sel, select] as const;
}

export type IconName = "books" | "users" | "chart" | "key" | "download" | "building" | "calendar" | "report" | "scale" | "scan" | "spark" | "list" | "archive" | "menu";

const PATHS: Record<IconName, string> = {
  books: "M5 4h4v16H5zM9 4h4v16H9zM14.5 5.5l3.9-1 3.6 14.5-3.9 1z",
  users: "M9 7a4 4 0 1 0 0 .01M3 21v-2a4 4 0 0 1 4-4h4a4 4 0 0 1 4 4v2M16 3.13a4 4 0 0 1 0 7.75M21 21v-2a4 4 0 0 0-3-3.85",
  chart: "M3 3v18h18M7 16v-4M11 16V8M15 16v-6M19 16V5",
  key: "M15 7a2 2 0 0 1 2 2M15 3a6 6 0 1 1-5.7 7.9L3 17.2V21h3.8v-2h2v-2h2l1.3-1.3A6 6 0 0 1 15 3z",
  download: "M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-2M7 11l5 5 5-5M12 4v12",
  building: "M3 21h18M5 21V7l8-4v18M19 21V11l-6-4M9 9v.01M9 12v.01M9 15v.01M9 18v.01",
  calendar: "M4 7a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2zM16 3v4M8 3v4M4 11h16",
  report: "M14 3v4a1 1 0 0 0 1 1h4M17 21H7a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h7l5 5v11a2 2 0 0 1-2 2zM9 17v-5M12 17v-1M15 17v-3",
  scale: "M7 20h10M6 6l6-1 6 1M12 3v17M9 12l-3-6-3 6a3 3 0 0 0 6 0M21 12l-3-6-3 6a3 3 0 0 0 6 0",
  scan: "M4 7V6a2 2 0 0 1 2-2h2M4 17v1a2 2 0 0 0 2 2h2M16 4h2a2 2 0 0 1 2 2v1M16 20h2a2 2 0 0 0 2-2v-1M5 12h14",
  spark: "M16 18a2 2 0 0 1 2 2 2 2 0 0 1 2-2 2 2 0 0 1-2-2 2 2 0 0 1-2 2zM16 6a2 2 0 0 1 2 2 2 2 0 0 1 2-2 2 2 0 0 1-2-2 2 2 0 0 1-2 2zM9 18a6 6 0 0 1 6-6 6 6 0 0 1-6-6 6 6 0 0 1-6 6 6 6 0 0 1 6 6z",
  list: "M9 6h11M9 12h11M9 18h11M5 6v.01M5 12v.01M5 18v.01",
  archive: "M3 4h18v4H3zM5 8v10a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8M10 12h4",
  menu: "M4 6h16M4 12h16M4 18h16",
};

export function Icon({ name, className = "h-5 w-5" }: { name: IconName; className?: string }) {
  return (
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className={className} aria-hidden="true">
      <path d={PATHS[name]} />
    </svg>
  );
}
