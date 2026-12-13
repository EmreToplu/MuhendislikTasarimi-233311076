// [YZ] Bologna sürümleme, soru–çıktı eşleştirmesi, YZ cevap anahtarı, öneriler ve YZ ayarlarına ait tipler.

/**
 * Soru–çıktı ilişkisi: priority 1 en çok eşleşen / 2 ikinci / 3 diğer (ağırlık sunucuda öncelikten hesaplanır);
 * relation öncelikten türer (1 → 0 birincil, 2/3 → 1 ikincil); source 0 elle / 1 YZ / 2 YZ düzenlendi.
 */
export interface OutcomeLink {
  outcomeId: number;
  relation: 0 | 1;
  /** yanıtta öncelikten hesaplanan ağırlık; istekte yok sayılır */
  weight: number | null;
  priority?: 1 | 2 | 3 | null;
  rationale?: string | null;
  source: 0 | 1 | 2;
  /** Öneri kabul edildi mi (elle eşleştirmeler hep true) */
  approved: boolean;
  /** [YZ] yapay zekâ önerisinin güveni (0-100); elle eşleştirmede yok */
  confidence?: number | null;
}
export interface RetiredLink { code: string; version: number; booklet: string; questions: number[] }

export interface OutcomeContribution {
  booklet: string;
  questionNo: number;
  relation: number;
  weight: number;
  questionPoints: number;
  weightedPoints: number;
  /** [YZ] öncelik 1/2/3 */
  priority?: number;
  rate: number;
  contribution: number;
}
export type OutcomeStatus = "Ok" | "NotMeasured" | "InsufficientData";

export interface Suggestion {
  id: number;
  kind: "konu_tekrari" | "ornek_soru" | "soru_ifadesi" | "diger";
  text: string;
  questionNos: number[];
  rate: number | null;
  outcomeCodes: string[];
  note: string | null;
  /** 0 öneri, 1 kabul, 2 düzenlendi, 3 reddedildi */
  status: 0 | 1 | 2 | 3;
  instructorText: string | null;
  decidedAt: string | null;
  model: string;
  modelVersion: string | null;
  /** "S7 · doğru oranı %32 · ÖÇ2" */
  evidence: string;
}

// ---------------------------------------------------------------- Bologna
export type DiffKind = "New" | "Changed" | "Removed";
export interface FieldChange { field: string; old: string | null; new: string | null }
export interface CourseDiff { key: string; courseCode: string; kind: DiffKind; fields: FieldChange[]; applicable: boolean; note: string | null }
export interface OutcomeDiff {
  key: string;
  courseCode: string;
  outcomeCode: string;
  kind: DiffKind;
  oldDescription: string | null;
  newDescription: string | null;
  existingId: number | null;
  existingVersion: number | null;
  usedInExams: boolean;
}
export interface BolognaCompare {
  sourceName: string;
  sourceCourseCount: number;
  sourceOutcomeCount: number;
  courses: CourseDiff[];
  outcomes: OutcomeDiff[];
}
export interface BolognaApplyResult { appliedCourses: number; appliedOutcomes: number; skipped: number; messages: string[] }

// ---------------------------------------------------------------- YZ cevap anahtarı
export interface QuestionFile { id: number; booklet: string; fileName: string; size: number }
export interface AiKeyQuestion {
  no: number;
  text: string;
  options: string[];
  correct: string | null;
  points: number | null;
  unreadable: boolean;
  reason: string | null;
  warning: string | null;
  /** Cevabın kitapçıkta nasıl belirtildiği (çoktan seçmeli ayrıştırma); yoksa null. */
  source?: AiKeySource | null;
}
export type AiKeySource = "anahtar_bolumu" | "kalin" | "alti_cizili" | "vurgu" | "renk" | "isaret" | "metin_satiri" | "eslestirme";
export interface AiKeyBooklet { booklet: string; fileName: string; questions: AiKeyQuestion[]; warnings: string[] }
export interface AiKeyParseResult {
  booklets: AiKeyBooklet[];
  model: string;
  modelVersion: string | null;
  notes: string[];
  examQuestionCount: number;
  isMultipleChoice: boolean;
}

// ---------------------------------------------------------------- YZ ayarları
export interface YzSettings { outcomeThreshold: number; aiEnabled: boolean; geminiConfigured: boolean; model: string; fallbackModels: string }
export interface AiStatus { enabled: boolean; configured: boolean }
export interface AiLogRow {
  id: number;
  at: string;
  userId: number | null;
  feature: string;
  model: string;
  modelVersion: string | null;
  promptChars: number;
  responseChars: number;
  success: boolean;
  errorCode: string | null;
}

export interface AiModelInfo { id: string; name: string; note: string }
export interface AiModelRow { model: string; name: string; enabled: boolean }
export interface AiModels { catalog: AiModelInfo[]; order: AiModelRow[]; retryDelaySeconds: number; isDefault: boolean }
