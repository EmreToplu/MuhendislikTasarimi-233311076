// [RAPOR] Rapor, soru bankası ve sürekli iyileştirme tipleri (sunucu: Dtos/RaporDtos.cs, Logic/ClassAnalysis.cs)
import type { ExamType, Semester } from "./types";

/** Madde analizi satırı. status: "Tamam" | "Yetersiz veri" | "İptal" | "Eşleşmedi" (Tamam dışında sayılar null). */
export interface ItemStat {
  questionNo: number;
  participants: number;
  /** Çoktan seçmelide doğru %, açık uçluda ortalama puanın soru puanına oranı (%) */
  correctRate: number;
  wrongRate: number | null;
  blankRate: number | null;
  p: number | null;
  d: number | null;
  rPbis: number | null;
  pLabel: string | null;
  dLabel: string | null;
  status: string;
}

/** Açık uçlu soru puan dağılımı; histogram: soru puanının %0–20 … %80–100 dilimleri. */
export interface OpenDist {
  questionNo: number;
  mean: number;
  stdDev: number;
  zero: number;
  partial: number;
  full: number;
  histogram: number[];
}

export interface LetterBand { letter: string; min: number; max: number; passing: boolean; count: number; rate: number }
export interface ClassAnalysis {
  total: number;
  present: number;
  absent: number;
  participationRate: number;
  passThreshold: number | null;
  passCount: number;
  failCount: number;
  passRate: number;
  letters: LetterBand[];
}

export interface Exemplars {
  high: string | null; mid: string | null; low: string | null;
  /** [RAPOR] her gruptan seçilen bütün öğrenciler ve öğretim elemanının seçtiği sayılar (0-5) */
  highList?: string[] | null; midList?: string[] | null; lowList?: string[] | null;
  highCount?: number; midCount?: number; lowCount?: number;
}
export interface OutcomeExtra { code: string; questionCount: number; totalPoints: number; studentCount: number; status: string }
export interface UnmeasuredOutcome { code: string; description: string }
export interface StudentOutcomeScore { code: string; earned: number; max: number; rate: number }

// ---------------------------------------------------------------- sürekli iyileştirme
export type ImprovementStatus = "Planned" | "Applied" | "Evaluated";
export interface ImprovementAction {
  id: number;
  courseCode: string;
  academicYear: string;
  semester: Semester;
  examId: number | null;
  examLabel: string | null;
  outcomeCode: string | null;
  problem: string;
  action: string;
  decidedBy: string;
  decidedAt: string;
  status: ImprovementStatus;
  effectNote: string;
  baselineRate: number | null;
  followUpRate: number | null;
  /** Önceki dönemde alınan önlem için bu dönemdeki aynı çıktının başarı oranı (otomatik öneri) */
  suggestedFollowUpRate: number | null;
  openFromPreviousTerm: boolean;
  /** Eski kayıt, bölümü doğrulanamadığı için yalnızca görüntülenir. */
  readOnly?: boolean;
}
export interface ImprovementData {
  courseCode: string;
  courseName: string;
  academicYear: string;
  semester: Semester;
  actions: ImprovementAction[];
  exams: { id: number; type: ExamType; completed: boolean }[];
  outcomeCodes: string[];
  currentRates: { code: string; rate: number }[];
}
export interface SaveImprovement {
  examId: number | null;
  outcomeCode: string | null;
  problem: string;
  action: string;
  status: ImprovementStatus;
  effectNote: string;
  baselineRate: number | null;
  followUpRate: number | null;
}
