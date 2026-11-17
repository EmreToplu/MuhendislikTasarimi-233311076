// [YZ] 5. adım: soru–çıktı bağlantılarının istemci durumu ve ağırlık yardımcıları (sunucudaki OutcomeWeights ile aynı kural).
import type { OutcomeLink } from "../../api/yzTypes";

export interface LinkMeta {
  relation: 0 | 1;
  /** null = varsayılan ağırlık (sunucu hesaplar) */
  weight: number | null;
  source: 0 | 1 | 2;
  approved: boolean;
  rationale: string;
}
/** kitapçık → soru no → çıktı id → bağlantı */
export type LinkMap = Record<string, Record<number, Record<number, LinkMeta>>>;

export const manualLink = (): LinkMeta => ({ relation: 0, weight: null, source: 0, approved: true, rationale: "" });

/** Birincil+ikincil varsa birincil toplam 0,7 / ikincil 0,3; yalnız biri varsa eşit. */
export function defaultWeights(relations: number[]): number[] {
  const n = relations.length;
  const p = relations.filter((r) => r === 0).length;
  const s = n - p;
  return relations.map((r) => (p === 0 || s === 0 ? 1 / n : r === 0 ? 0.7 / p : 0.3 / s));
}

/** Bir sorudaki bağlantıların geçerli ağırlıkları (sunucunun normalize edeceği değerlerin aynısı). */
export function effectiveWeights(links: LinkMeta[]): number[] {
  if (links.length === 0) return [];
  if (links.some((l) => l.weight == null || l.weight < 0)) return defaultWeights(links.map((l) => l.relation));
  const sum = links.reduce((a, l) => a + (l.weight as number), 0);
  return sum <= 1e-9 ? defaultWeights(links.map((l) => l.relation)) : links.map((l) => (l.weight as number) / sum);
}

export const resetWeights = (m: Record<number, LinkMeta>) => {
  for (const l of Object.values(m)) l.weight = null;
};

export function toDto(id: number, l: LinkMeta): OutcomeLink {
  return { outcomeId: id, relation: l.relation, weight: l.weight, rationale: l.rationale, source: l.source, approved: l.approved };
}
