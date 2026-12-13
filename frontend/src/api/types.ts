// Sunucu (ASP.NET Core) DTO'larının TypeScript karşılıkları.
import type { CourseRole } from "./rolesTypes"; // [ROLLER]
import type { OutcomeContribution, OutcomeLink, OutcomeStatus, QuestionFile, RetiredLink, Suggestion } from "./yzTypes"; // [YZ]
import type { ClassAnalysis, Exemplars, ItemStat, OpenDist, OutcomeExtra, StudentOutcomeScore, UnmeasuredOutcome } from "./raporTypes"; // [RAPOR]

export type UserRole = "Dean" | "Instructor" | "DepartmentHead" | "Assistant"; // [ROLLER] Dekanlık Yönetimi · Öğretim Elemanı · Bölüm Başkanı · Asistan
// [SINAV] Proje/Ödev/Uygulama/Kısa sınav birden fazla olabilir (bileşen)
export type ExamType = "Vize" | "Final" | "Butunleme" | "Proje" | "Odev" | "Uygulama" | "KisaSinav";
// [SINAV] Mixed = karma (ilk K soru çoktan seçmeli, kalanı açık uçlu)
export type ExamMethod = "MultipleChoice" | "OpenEnded" | "Mixed";
export type ProjectMode = "None" | "AddOnTop" | "Include";
export type MatchStatus = "None" | "Exact" | "Fuzzy" | "Manual";
export type Semester = "Guz" | "Bahar" | "Yaz";
export type ResetStatus = "Pending" | "Approved" | "Rejected";
export type MakeupRule = "MakeupReplacesFinal" | "HigherOfBoth";

export interface UserInfo {
  id: number;
  fullName: string;
  email: string;
  staffNo: string;
  title: string;
  role: UserRole;
  mustChangePassword: boolean;
  departmentId?: number | null; // [ROLLER]
  departmentName?: string | null;
}
export interface LoginResponse { token: string; user: UserInfo }

/** [RAPOR] Sınav raporunun bölüm başkanlığına gönderim durumu */
export type ReportStatus = "Draft" | "Submitted" | "RevisionRequested";
export interface ReportFlow {
  status: ReportStatus;
  submittedAt?: string | null;
  submittedBy?: string | null;
  reviewNote?: string | null;
  reviewedAt?: string | null;
  reviewedBy?: string | null;
  /** Sorumlu öğretim elemanı: gönder / düzeltip yeniden gönder */
  canSubmit: boolean;
  /** Bölüm başkanı / dekanlık: revizyon iste */
  canRequestRevision: boolean;
}

export interface ExamSummary {
  id: number;
  type: ExamType;
  method: ExamMethod;
  completedStep: number;
  isCompleted: boolean;
  studentCount: number;
  average: number | null;
  updatedAt: string;
  /** [SINAV] Bileşen adı (ör. "Kısa Sınav 1"); Vize/Final/Bütünlemede boş */
  title?: string | null;
  sequence?: number;
  /** [SINAV] Bileşenin bağlı olduğu ana sınav (Vize / Final / Bütünleme) ve o sınavın notundaki yüzdesi */
  parentType?: ExamType | null;
  parentWeight?: number;
  /** 4. adımda sınava eklenen proje notları: AddOnTop = üzerine eklenir, Include = sınav notuna dahil; weight = etki (%) */
  projects?: { id?: number; name: string; mode: "None" | "AddOnTop" | "Include"; weight: number; kind?: ExamType; scoreCount?: number }[];
  /** [RAPOR] gönderim durumu, gönderim tarihi, revizyon notu */
  reportStatus?: ReportStatus;
  reportSubmittedAt?: string | null;
  reportReviewNote?: string | null;
}

export interface Course {
  id: number;
  code: string;
  name: string;
  academicYear: string;
  semester: Semester;
  department: string;
  educationType: string;
  classLevel: string;
  instructors: string[];
  exams: ExamSummary[];
  canEvaluateTerm: boolean;
  isMine: boolean;
  // [ROLLER] myRole: dersi veren (Sorumlu / Asistan) ya da null (yalnızca görüntüleyen: bölüm başkanı, dekanlık)
  myRole?: CourseRole | null;
  canWrite?: boolean;
  isResponsible?: boolean;
  departmentId?: number | null;
  // [YZ] Bologna'dan dolan ders bilgisi ve derse özel çıktı başarı eşiği
  credit?: number | null;
  ects?: number | null;
  curriculumSemester?: number | null;
  outcomeThreshold?: number | null;
  /** [ROLLER] Dersin dönemi kapalı/arşivli: hiçbir veri değiştirilemez. */
  termClosed?: boolean;
}

export interface Exam {
  id: number;
  courseId: number;
  courseCode: string;
  courseName: string;
  academicYear: string;
  type: ExamType;
  method: ExamMethod;
  completedStep: number;
  totalPoints: number;
  questionCount: number;
  bookletCount: number;
  questionPoints: number[];
  commonBonus: number;
  opticalFileName: string | null;
  classListFileName: string | null;
  examTypeWarning: string | null;
  /** [SINAV] */
  title?: string | null;
  sequence?: number;
  /** Karmada çoktan seçmeli soru sayısı (K) */
  mcQuestionCount?: number;
}

export interface UploadResult {
  studentCount: number;
  opticalRecordCount: number;
  answerKeyCount: number;
  detectedQuestionCount: number;
  encodingName: string | null;
  warnings: string[];
  examTypeWarning: string | null;
}

export interface BookletKey { booklet: string; answers: string[] }
export interface AnswerKeyData {
  totalPoints: number;
  questionCount: number;
  bookletCount: number;
  keys: BookletKey[];
  opticalKeys: BookletKey[];
  questionPoints: number[];
  detectedQuestionCount: number;
  /** Optikte ve anahtarda geçen en büyük şıkka göre şık sayısı (0 = bilinmiyor) */
  detectedChoiceCount: number;
  /** [SINAV] Karmada çoktan seçmeli soru sayısı; kitapçık karşılığı bilinmeyen farklı puanlı sorular için uyarılar */
  mcQuestionCount?: number;
  pointWarnings?: string[] | null;
  // [YZ] 1. adımda yüklenen soru dosyaları; YZ kaynaklı anahtar onay durumu
  questionFiles?: QuestionFile[] | null;
  aiSourced?: boolean;
  approvedAt?: string | null;
}

export interface OpticalRecord { id: number; studentNo: string; name: string; booklet: string }
export interface MatchingRow {
  resultId: number;
  studentNo: string;
  fullName: string;
  recordId: number | null;
  matchType: MatchStatus;
  recordStudentNo: string | null;
  recordName: string | null;
  matchNote: string | null;
  suggestions: OpticalRecord[];
  /** [SINAV] Şüpheli (bulanık) eşleşme önerisi; onaylanmadan uygulanmaz */
  suggested?: OpticalRecord | null;
  suggestedNote?: string | null;
}
export interface InvalidRecord { id: number; studentNoRaw: string; name: string; booklet: string; reason: string }
export interface MatchingData {
  totalStudents: number;
  exactCount: number;
  fuzzyCount: number;
  manualCount: number;
  unmatchedCount: number;
  students: MatchingRow[];
  unusedRecords: OpticalRecord[];
  /** Optikteki tüm öğrenci kayıtları (serbest kalanları göstermek için) */
  allRecords: OpticalRecord[];
  /** [SINAV] Numarası hatalı/okunamayan, hiçbir öğrenciye atanmamış kayıtlar */
  invalidRecords?: InvalidRecord[] | null;
  suggestionCount?: number;
  expectedNoLength?: number;
}

export interface GradeRow {
  resultId: number;
  studentNo: string;
  fullName: string;
  absent: boolean;
  booklet: string | null;
  correct: number;
  wrong: number;
  blank: number;
  rawScore: number;
  /** Öğrenciye özel bonus (ortak bonusa ek). */
  bonus: number;
  /** Proje id → proje notu */
  projectScores: Record<string, number | null>;
  finalScore: number;
  /** Karmada: açık uçlu soru puanları (çoktan seçmeli kısım mcScore'dadır) */
  questionScores: number[];
  /** [SINAV] karmada çoktan seçmeli puan; optik kaydı var mı */
  mcScore?: number;
  hasOptical?: boolean;
}
export interface ExamProject {
  id: number;
  name: string;
  mode: ProjectMode;
  weight: number;
  isActive: boolean;
  scoreCount: number;
  /** Bileşen türü: Proje, Odev, Uygulama, KisaSinav */
  kind?: ExamType;
}
export interface GradesData {
  method: ExamMethod;
  questionCount: number;
  questionPoints: number[];
  totalPoints: number;
  commonBonus: number;
  projects: ExamProject[];
  rows: GradeRow[];
  /** [SINAV] Karmada: questionCount/questionPoints/questionScores açık uçlu kısmı kapsar */
  mcQuestionCount?: number;
  mcTotalPoints?: number;
}

/** version / isActive [YZ]: Bologna sürümleme (etkin sürüm gösterilir) */
export interface Outcome { id: number; code: string; description: string; version?: number; isActive?: boolean }
export interface QuestionOutcomeMap { questionNo: number; outcomeIds: number[]; booklet?: string | null; links?: OutcomeLink[] | null }
export interface OutcomesData {
  courseCode: string;
  questionCount: number;
  outcomes: Outcome[];
  bolognaAvailable: number;
  map: QuestionOutcomeMap[];
  /** Sınavın kitapçıkları (cevap anahtarından; açık uçluda ["A"]) */
  booklets: string[];
  /** Kitapçıklar arası soru karşılıkları: kitapçık → (ilk kitapçık soru no → o kitapçıktaki soru no) */
  links?: Record<string, Record<string, number>>;
  /** [YZ] Eski (pasif) sürümlere bağlı eşleştirmeler (yalnızca bilgi) */
  retired?: RetiredLink[] | null;
  /** [YZ] Son otomatik eşleştirme (applied=false: 5. adım bu sonuçtan sonra kaydedilmedi, öneriler geri yüklenir) */
  lastAutoMatch?: SavedAutoMatch | null;
}

// ---------------------------------------------------------------- Sınav ile otomatik eşleştirme
/** figures: [YZ] Word'den okunan şekil sayısı (eşleştirmede görsel olarak gönderilir) */
export interface AutoQuestion { no: number; stem: string; options: string[]; figures?: number }
export interface AutoBooklet {
  key: number;
  fileName: string;
  letter: string | null;
  /** "content" (dosya içi başlık), "filename" ya da null (bulunamadı, varsayıldı) */
  letterSource: string | null;
  questions: AutoQuestion[];
  warnings: string[];
}
export interface AutoPair { otherKey: number; refNo: number; otherNo: number; score: number; method: "exact" | "similar" | "suggested" | "ai" | "manual" }
export interface AutoParseResult {
  booklets: AutoBooklet[];
  matched: AutoPair[];
  suggestions: AutoPair[];
  examBooklets: string[];
  examQuestionCount: number;
  geminiConfigured: boolean;
  warnings: string[];
}
export interface MasterQuestion { id: number; text: string; mappings: Record<string, number> }
export interface AutoOutcomeItem {
  master_question_id: number;
  booklet_mappings: Record<string, number>;
  /** Sorunun ölçtüğü çıktılar (bir ya da daha fazla), en güçlü ilişkili önce. */
  matched_lo_codes: string[];
  confidence_reason: string;
  outcome_ids: number[];
  // [YZ] birincil / ikincil çıktı ve gerekçe
  primary_lo?: string | null;
  secondary_los?: string[] | null;
  rationale?: string | null;
  primary_outcome_id?: number | null;
  secondary_outcome_ids?: number[] | null;
  /** [YZ] outcome_ids ile aynı sırada öncelik (ilk 1, ikinci 2, kalanlar 3); eski kayıtlarda yok */
  priorities?: number[] | null;
  /** [YZ] 1. öncelikli çıktıya güven (0-100); result.lowConfidence altı "düşük güven" */
  confidence?: number | null;
  /** [YZ] soruda şekil: "sent" görsel gönderildi, "pdf" PDF gönderildi, "unsupported" gönderilemedi */
  figure?: "sent" | "pdf" | "unsupported" | null;
}
/** model: yanıtı veren Gemini modeli; notes: kota/yoğunluk nedeniyle yapılan yeniden denemeler ve model geçişleri. */
export interface AutoAiPairs { pairs: AutoPair[]; model: string; notes: string[] }
export interface AutoOutcomeResult {
  items: AutoOutcomeItem[]; warnings: string[]; model: string; notes: string[];
  /** [YZ] bu değerin altındaki güven düşük sayılır (varsayılan 70) */
  lowConfidence?: number;
  /** [YZ] bu eşleştirmede gönderilen istek sayısı (en fazla 5) */
  requestsUsed?: number | null;
}
export interface SavedAutoMatch { result: AutoOutcomeResult; optionMaps?: Record<string, Record<string, string>> | null; at: string; applied: boolean }

export interface ScoreSummary { count: number; mean: number; median: number; stdDev: number; min: number; max: number }
export interface HistogramBin { label: string; from: number; to: number; count: number }
/** Kısa sınav analizi. stale: analizden sonra sınav verisi değişti; edited: öğretim üyesi düzenledi. */
export interface ExamAnalysis {
  summary: string; action: string; generatedAt: string; stale: boolean; edited: boolean;
  /** Analizi üreten model, ör. "Gemini 3.6 Flash" (eski analizlerde yok). */
  model?: string | null;
  /** Yalnızca yeni üretimde: yeniden denemeler / model geçişleri. */
  notes?: string[] | null;
  /** [YZ] Genel değerlendirme bölümleri (eski analizlerde summary/action'dan türetilir) ve kaynağı. */
  sections?: EvaluationSections | null;
  source?: EvaluationSource;
}
/** [YZ] Genel değerlendirme kartının sistemce hesaplanan sayıları (tasarım A). */
export interface EvaluationFacts {
  count: number; mean: number; median: number; passRate: number | null; threshold: number;
  outcomesReached: number; outcomesMeasured: number;
  outcomes: { code: string; description: string; rate: number | null; status: OutcomeStatus; below: boolean }[];
  hardest: { no: number; rate: number }[];
  distractors: number[];
  unmapped: number[];
}
export interface EvaluationSections { genelBasari: string; zorlanilanKonular: string; basariliCiktilar: string; eksikKazanimlar: string; iyilestirmeOnerileri: string }
export type EvaluationSource = "ai" | "ai_edited" | "manual";
export interface QuestionStat {
  questionNo: number;
  correctAnswer: string;
  correctRate: number;
  choices: Record<string, number>;
  maxPoints: number;
  averageScore: number;
}
export interface BookletStats { booklet: string; studentCount: number; questions: QuestionStat[]; items?: ItemStat[] | null; openDist?: OpenDist[] | null } // [RAPOR] items: madde analizi; openDist: açık uçlu puan dağılımı
export interface OutcomeStat {
  code: string; description: string; questions: number[]; successRate: number; bookletQuestions?: Record<string, number[]>;
  // [YZ] sürüm, durum, ölçen soru sayısı, toplam puan, ilişkili öğrenci sayısı, hesap ayrıntısı
  outcomeId?: number; version?: number; isActive?: boolean; status?: OutcomeStatus;
  measuringQuestions?: number; totalPoints?: number; relatedStudents?: number; details?: OutcomeContribution[] | null;
  /** [YZ] bookletQuestions ile aynı sırada her sorunun önceliği (1/2/3) */
  bookletPriorities?: Record<string, number[]> | null;
}
export interface StudentAnswer { questionNo: number; given: string; correct: string; status: string; score: number; maxPoints: number }
export interface ReportStudent {
  studentNo: string;
  fullName: string;
  absent: boolean;
  booklet: string | null;
  correct: number;
  wrong: number;
  blank: number;
  finalScore: number;
  answers: StudentAnswer[];
  /** [RAPOR] öğrencinin çıktı başarısı (ilgili sorulardan alınan puan / maksimum) */
  outcomeScores?: StudentOutcomeScore[] | null;
}
export interface Report {
  exam: Exam;
  summary: ScoreSummary;
  absentCount: number;
  histogram: HistogramBin[];
  booklets: BookletStats[];
  outcomes: OutcomeStat[];
  students: ReportStudent[];
  /** Sınavda kullanılan şıklar, ör. "ABCD" (açık uçluda boş) */
  choiceLetters: string;
  /** Çok kitapçıkta tüm öğrenciler, A kitapçığının soru sırasıyla ("Tümü") */
  allBooklets?: BookletStats | null;
  /** "Tümü" ile ilgili açıklamalar (eşleştirilmeyen sorular, katılmayan kitapçıklar) */
  allNotes?: string[] | null;
  /** "Tümü"nde analiz edilmeyen (0 gösterilen) ilk kitapçık soruları */
  allMissing?: number[] | null;
  /** Yapay zekâ sınav analizi (oluşturulduysa) */
  analysis?: ExamAnalysis | null;
  /** [SINAV] Karma: açık uçlu soruların istatistikleri; puan uyarıları */
  openQuestions?: QuestionStat[] | null;
  pointWarnings?: string[] | null;
  // [YZ] iyileştirme önerileri, öğretim elemanının değerlendirmesi, çıktı başarı eşiği (%), YZ açık mı
  suggestions?: Suggestion[] | null;
  instructorEvaluation?: string | null;
  outcomeThreshold?: number;
  aiEnabled?: boolean;
  // [RAPOR]
  class?: ClassAnalysis | null;
  exemplars?: Exemplars | null;
  outcomeExtras?: OutcomeExtra[] | null;
  unmeasured?: UnmeasuredOutcome[] | null;
  /** [RAPOR2] Kullanıcı bu derse yazabiliyor mu? false (bölüm başkanı/dekanlık): analiz ve öneri düğmeleri gizlenir. */
  canWrite?: boolean;
  /** [RAPOR] gönderim durumu ve bu kullanıcının yapabilecekleri */
  flow?: ReportFlow | null;
  /** [RAPOR] kritik anomaliler; görüntüleyen (içerik buna göre kırpılır) */
  anomalies?: ReportAnomaly[] | null;
  viewer?: ReportViewer;
  /** [YZ] genel değerlendirme kartının sayıları */
  evaluationFacts?: EvaluationFacts | null;
}

/** [RAPOR] Writer: dersi verenler (tam); DepartmentHead: öğrenci listesi yok, madde analizi özet; Dean: özet. */
export type ReportViewer = "Writer" | "DepartmentHead" | "Dean";
export interface ReportAnomaly { level: "Kritik" | "Uyarı"; code: string; message: string }

/** [RAPOR] Dönem değerlendirmesi raporunun gönderim durumu ve sınav raporu rozetleri. */
export interface TermFlow {
  status: ReportStatus;
  submittedAt?: string | null;
  submittedBy?: string | null;
  reviewNote?: string | null;
  reviewedAt?: string | null;
  reviewedBy?: string | null;
  canSubmit: boolean;
  canRequestRevision: boolean;
  blockReason?: string | null;
  exams: { id: number; type: ExamType; sequence: number; title?: string | null; completedStep: number; status: ReportStatus; submittedAt?: string | null }[];
}

export interface GradeRange { letter: string; min: number; max: number; description: string; coefficient: number }
export interface TermRow {
  studentNo: string;
  fullName: string;
  midterm: number | null;
  midtermAbsent: boolean;
  final: number | null;
  finalAbsent: boolean;
  makeup: number | null;
  makeupAbsent: boolean;
  usedMakeup: boolean;
  termScore: number | null;
  letter: string | null;
  /** [SINAV] Plan bileşenlerine göre hücreler (Vize, Final, Proje, Odev, Uygulama, KisaSinav) */
  components?: Record<string, { score: number | null; absent: boolean; registered: boolean }> | null;
}
export interface TermData {
  available: boolean;
  reason: string | null;
  midtermWeight: number;
  finalWeight: number;
  makeupRule: MakeupRule;
  hasMakeup: boolean;
  ranges: GradeRange[];
  rows: TermRow[];
  letterCounts: { letter: string; count: number }[];
  /** [SINAV] Plan bileşenleri, kesinleştirme durumu */
  components?: { key: string; label: string; weight: number }[] | null;
  finalized?: boolean;
  finalizedAt?: string | null;
  finalizedBy?: string | null;
  finalizeReason?: string | null;
  stale?: boolean;
  staleCount?: number;
  customPlan?: boolean;
}

// ---------------------------------------------------------------- Yönetim
export interface PasswordRequest {
  id: number;
  userId: number;
  fullName: string;
  email: string;
  staffNo: string;
  status: ResetStatus;
  createdAt: string;
  resolvedAt: string | null;
}
export interface AdminUser {
  id: number;
  fullName: string;
  email: string;
  staffNo: string;
  title: string;
  role: UserRole;
  isActive: boolean;
  mustChangePassword: boolean;
  courseIds: number[];
  departmentId?: number | null; // [ROLLER]
  /** Kullanıcı şifresini değiştirene kadar geçici şifre yeniden görüntülenebilir. */
  hasTempPassword?: boolean;
  /** Geçici şifrenin son geçerlilik zamanı (UTC); null: süresiz. */
  tempPasswordExpiresAt?: string | null;
}
export interface AdminCourse { id: number; code: string; name: string; academicYear: string; semester: Semester; departmentId?: number | null }
export interface GradingScheme { id: number; name: string; isActive: boolean; ranges: GradeRange[] }
export interface GradingData { midtermWeight: number; finalWeight: number; makeupRule: MakeupRule; schemes: GradingScheme[] }
export interface OpticalLayout {
  id: number;
  name: string;
  isActive: boolean;
  studentNoStart: number;
  studentNoEnd: number;
  examTypePos: number;
  nameStart: number;
  nameEnd: number;
  bookletPos: number;
  answersStart: number;
  answerKeyMarker: string;
  midtermCode: string;
  finalCode: string;
  makeupCode: string;
  /** Ayar ekranındaki önizleme satırı; Kaydet ile saklanır */
  sampleLine?: string | null;
}
