// [RAPOR] Bölüm başkanı ve dekanlık rapor merkezi (GET /api/report-center/...).
import type { ReportStatus, Semester } from "./types";

export interface InboxItem {
  kind: "Exam" | "Term";
  courseId: number;
  examId: number | null;
  courseCode: string;
  courseName: string;
  academicYear: string;
  semester: Semester;
  departmentId: number | null;
  departmentName: string;
  label: string;
  instructors: string;
  status: ReportStatus;
  submittedAt: string | null;
  submittedBy: string | null;
  reviewNote: string | null;
  reviewedAt: string | null;
  canRequestRevision: boolean;
}
export interface Inbox { items: InboxItem[]; pendingTermReports: number; pendingExamReports: number }

export interface AccOutcome { code: string; description: string; rate: number | null; status: string; programOutcomes: number[]; belowThreshold: boolean }
export interface AccCourse {
  courseId: number; code: string; name: string; academicYear: string; semester: Semester; instructors: string;
  threshold: number; outcomes: AccOutcome[]; mappingMissing: boolean;
}
export interface AccProgramRow {
  no: number; code: string; description: string; rate: number | null; outcomeCount: number; courseCount: number; belowThreshold: boolean; courses: string[];
}
export interface Accreditation {
  departmentId: number; departmentName: string; year: string; semester: Semester | null; reportDate: string;
  programs: AccProgramRow[]; courses: AccCourse[]; threshold: number; hasProgramOutcomes: boolean; coursesWithoutMapping: number;
}

export interface SectionRow { courseId: number; instructors: string; students: number; average: number | null; passRate: number | null; termAvailable: boolean }
export interface SectionGroup { code: string; name: string; academicYear: string; semester: Semester; sections: SectionRow[]; inconsistent: boolean }
export interface TrendPoint { courseId: number; label: string; average: number | null; passRate: number | null; students: number }
export interface TrendRow { code: string; name: string; points: TrendPoint[]; change: number | null; flag: boolean }
export interface Consistency { sections: SectionGroup[]; trends: TrendRow[]; sectionAverageSpread: number; sectionPassSpread: number; trendChange: number }

export interface CurriculumItem {
  courseCode: string; courseName: string; outcomeCode: string; description: string;
  firstTerm: string; firstRate: number; secondTerm: string; secondRate: number; suggestion: string;
}
export interface Curriculum { items: CurriculumItem[]; threshold: number }

export interface AlertItem {
  level: "Kritik" | "Uyarı"; code: string; message: string; courseId: number; examId: number | null;
  courseCode: string; courseName: string; label: string; departmentName: string;
}
export interface Alerts { items: AlertItem[] }

export interface DeptCompareRow {
  departmentId: number; departmentName: string; courses: number; students: number; gno: number | null; failRate: number | null;
  passRate: number | null; average: number | null; programOutcomeAverage: number | null; programOutcomesBelow: number;
}
export interface DeptTrend { departmentId: number; departmentName: string; points: TrendPoint[] }
export interface FacultyCompare { year: string; semester: Semester | null; departments: DeptCompareRow[]; trends: DeptTrend[]; trendLabels: string[] }

export interface Bottleneck {
  courseId: number; code: string; name: string; departmentName: string; instructors: string; academicYear: string; semester: Semester;
  students: number; failRate: number | null; average: number | null;
}
export interface Bottlenecks { threshold: number; items: Bottleneck[] }

export interface KpiCourse {
  courseId: number; code: string; name: string; instructors: string; exams: number; examReportsSent: number;
  termStatus: ReportStatus; termSubmittedAt: string | null; timeliness: "Zamanında" | "Geç" | "Gönderilmedi" | "Bekliyor";
}
export interface KpiDept {
  departmentId: number; departmentName: string; closedAt: string | null; courses: number; exams: number; examReportsSent: number;
  termReportsSent: number; onTime: number; late: number; missing: number; completionRate: number; items: KpiCourse[];
}
export interface Kpi { year: string; semester: Semester | null; departments: KpiDept[] }
