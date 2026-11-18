// [SINAV] Not değişikliği geçmişi, ders değerlendirme planı ve sürümlü kural tipleri.
import type { MakeupRule, Semester } from "./types";

export interface GradeChange {
  id: number;
  studentNo: string;
  /** "ManualScore" | "Bonus" | "CommonBonus" | "QuestionScore[n]" | "Absent" | "Project:<ad>" */
  field: string;
  oldValue: string | null;
  newValue: string | null;
  userName: string;
  at: string;
  reason: string | null;
  // [KABUL] toplu değişiklik (bir kaydetme işlemi) bilgisi
  batchId?: string | null;
  batchSize?: number;
  isUndo?: boolean;
  undone?: boolean;
}

export interface EvaluationPlan {
  weights: Record<string, number>;
  makeupRule: MakeupRule | null;
  isDefault: boolean;
  defaultWeights: Record<string, number>;
  defaultMakeupRule: MakeupRule;
  options: { key: string; label: string; examCount: number }[];
  finalized: boolean;
}

export interface RuleVersion {
  id: number;
  kind: "Weights" | "GradeScale" | "MakeupRule";
  jsonValue: string;
  effectiveYear: string;
  effectiveSemester: Semester;
  effectiveFrom: string;
  createdBy: string;
  createdAt: string;
}
