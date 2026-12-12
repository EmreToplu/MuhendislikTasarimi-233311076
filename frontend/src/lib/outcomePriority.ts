// [YZ] Soru–çıktı öncelikleri: renkler ve adlar tek yerde (sunucudaki OutcomePriorityColors ile aynı).
// 1 = soruyla en çok eşleşen çıktı (soruda en fazla 1) · 2 = en çok uyuşan ikinci çıktı (en fazla 1) · 3 = diğer uyuşan çıktılar.
import type { CSSProperties } from "react";

export type Priority = 1 | 2 | 3;

export const PRIORITY_COLORS: Record<Priority, { bg: string; border: string; text: string }> = {
  1: { bg: "#FAECE7", border: "#D85A30", text: "#712B13" },
  2: { bg: "#E6F1FB", border: "#378ADD", text: "#0C447C" },
  3: { bg: "#E1F5EE", border: "#1D9E75", text: "#085041" },
};

export const PRIORITY_LABEL: Record<Priority, string> = {
  1: "En çok eşleşen",
  2: "İkinci",
  3: "Diğer uyuşan",
};

export const PRIORITY_TITLE: Record<Priority, string> = {
  1: "1. öncelik: soruyla en çok eşleşen çıktı",
  2: "2. öncelik: en çok uyuşan ikinci çıktı",
  3: "3. öncelik: diğer uyuşan çıktılar",
};

export const asPriority = (p: number | null | undefined): Priority => (p === 1 || p === 2 || p === 3 ? p : 3);

/** Rozet / kutucuk biçimi: dolu zemin, renkli kenar ve yazı. pending: onay bekleyen öneri (kesikli, soluk). */
export function priorityStyle(p: number, pending = false): CSSProperties {
  const c = PRIORITY_COLORS[asPriority(p)];
  return { background: c.bg, borderColor: c.border, color: c.text, borderStyle: pending ? "dashed" : "solid", opacity: pending ? 0.75 : 1 };
}

/** Küçük renk noktası. */
export const priorityDot = (p: number, pending = false): CSSProperties => {
  const c = PRIORITY_COLORS[asPriority(p)];
  return pending ? { background: "transparent", border: `1.5px dashed ${c.border}` } : { background: c.border };
};
