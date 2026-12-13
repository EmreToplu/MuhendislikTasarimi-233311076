// [YZ] 5. adım: soru–çıktı bağlantılarının istemci durumu ve öncelik asistanları.
// Ağırlık istemcide tutulmaz: sunucu öncelikten hesaplar (OutcomeWeights.FromPriorities).
import type { OutcomeLink } from "../../api/yzTypes";
import type { Priority } from "../../lib/outcomePriority";

export interface LinkMeta {
  priority: Priority;
  source: 0 | 1 | 2;
  approved: boolean;
  rationale: string;
  /** [YZ] yapay zekâ önerisinin güveni (0-100) */
  confidence?: number | null;
}

/** [YZ] Bu güvenin altındaki yapay zekâ önerisi "düşük güven": ayrıca işaretlenir, toplu kabulde atlanır (sunucudaki AutoMatchService.LowConfidence). */
export const LOW_CONFIDENCE = 70;
/** Onay bekleyen ve güveni düşük öneri mi? */
export const isLowConfidence = (l: LinkMeta) => !l.approved && l.source === 1 && l.confidence != null && l.confidence < LOW_CONFIDENCE;
/** bir sorunun bağlantıları: çıktı id → bağlantı */
export type LinkRow = Record<number, LinkMeta>;
/** kitapçık → soru no → çıktı id → bağlantı */
export type LinkMap = Record<string, Record<number, LinkRow>>;

export const manualLink = (priority: Priority): LinkMeta => ({ priority, source: 0, approved: true, rationale: "" });

/** Soruda boş olan en küçük öncelik (1 yoksa 1, 2 yoksa 2, ikisi de varsa 3). */
export function freePriority(row: LinkRow): Priority {
  const used = new Set(Object.values(row).map((l) => l.priority));
  return !used.has(1) ? 1 : !used.has(2) ? 2 : 3;
}

/** Elle değişiklik: YZ önerisi düzenlenirse "YZ düzenlendi" ve kabul edilmiş sayılır. */
const touched = (l: LinkMeta, p: Priority): LinkMeta => ({ ...l, priority: p, approved: true, source: l.source === 1 ? 2 : l.source });

/**
 * Çıktıyı doğrudan bir önceliğe koyar. 1 ya da 2 başka bir çıktıda doluysa o çıktı bir alt önceliğe kayar (1 → 2, 2 → 3),
 * kayan çıktı da yerini doldurursa zincir devam eder.
 */
export function assign(row: LinkRow, id: number, p: Priority): LinkRow {
  const next: LinkRow = { ...row };
  let cur: number | undefined = id;
  let level: Priority = p;
  while (cur != null) {
    const holder: number | undefined = level < 3
      ? Object.keys(next).map(Number).find((k) => k !== cur && next[k].priority === level)
      : undefined;
    next[cur] = next[cur] ? touched(next[cur], level) : manualLink(level);
    if (holder == null) break;
    cur = holder;
    level = (level + 1) as Priority;
  }
  return next;
}

/** Tıklama döngüsü: yoksa en küçük boş öncelik; varsa bir sonraki öncelik (1 → 2 → 3 → kaldır). */
export function cycle(row: LinkRow, id: number): LinkRow {
  const l = row[id];
  if (!l) return assign(row, id, freePriority(row));
  if (l.priority === 3) return remove(row, id);
  return assign(row, id, (l.priority + 1) as Priority);
}

export function remove(row: LinkRow, id: number): LinkRow {
  const next = { ...row };
  delete next[id];
  return next;
}

/** Bağlantılar öncelik sırasıyla (1, 2, 3; eşitlerde çıktı sırası korunur). */
export const ordered = (row: LinkRow, order: number[]) =>
  order.filter((id) => row[id]).sort((a, b) => row[a].priority - row[b].priority);

export function toDto(id: number, l: LinkMeta): OutcomeLink {
  return { outcomeId: id, relation: l.priority === 1 ? 0 : 1, weight: null, priority: l.priority, rationale: l.rationale, source: l.source, approved: l.approved,
    confidence: l.source === 1 ? l.confidence ?? null : null };
}
