// [RAPOR2] Dönem raporu, dönemler arası karşılaştırma, bölüm ve fakülte raporu tipleri (sunucu: Dtos/Rapor2Dtos.cs)
import type { Semester, TermData } from "./types";

export type OutcomeStatusName = "Ok" | "NotMeasured" | "InsufficientData";

export interface TermOutcome {
  code: string;
  description: string;
  version: number;
  rate: number | null;
  status: OutcomeStatusName;
  examCount: number;
  totalPoints: number;
  relatedStudents: number;
  measuringQuestions: number;
  belowThreshold: boolean;
}

export interface TermSummary {
  total: number;
  graded: number;
  average: number | null;
  min: number | null;
  max: number | null;
  passed: number;
  failed: number;
  passRate: number | null;
  failRate: number | null;
}

export interface ComparisonLetter { letter: string; count: number; rate: number; failing: boolean }
export interface ComparisonTerm {
  courseId: number;
  academicYear: string;
  semester: Semester;
  label: string;
  isCurrent: boolean;
  finalized: boolean;
  students: number;
  average: number | null;
  passRate: number | null;
  letters: ComparisonLetter[];
}
/** status: "Ok" | "NotMeasured" | "InsufficientData" | "Yok" (o dönemde çıktı yok) */
export interface ComparisonCell { courseId: number; rate: number | null; status: string; version: number; description: string | null }
export interface ComparisonOutcome { code: string; description: string; changed: boolean; changeNotes: string[]; cells: ComparisonCell[] }
export interface ComparisonChange { code: string; fromVersion: number; toVersion: number; fromTerm: string; toTerm: string; toValidFrom: string | null; note: string }
export interface Comparison {
  courseCode: string;
  courseName: string;
  terms: ComparisonTerm[];
  letterOrder: string[];
  outcomes: ComparisonOutcome[];
  changes: ComparisonChange[];
  outcomeThreshold: number;
}

export interface TermReport {
  courseId: number;
  courseCode: string;
  courseName: string;
  academicYear: string;
  semester: Semester;
  department: string;
  instructors: string;
  reportDate: string;
  term: TermData;
  summary: TermSummary;
  outcomes: TermOutcome[];
  outcomeThreshold: number;
  outcomesFromSnapshot: boolean;
  completedExamCount: number;
  examCount: number;
  comparison: Comparison;
  /** [RAPOR] görüntüleyen (Writer | DepartmentHead | Dean) ve dönem raporu akışı */
  viewer?: "Writer" | "DepartmentHead" | "Dean";
  flow?: import("./types").TermFlow | null;
}

// ---------------------------------------------------------------- bölüm / fakülte
export interface OrgCourseRow {
  courseId: number;
  code: string;
  name: string;
  academicYear: string;
  semester: Semester;
  instructors: string;
  examCount: number;
  completedExamCount: number;
  termAvailable: boolean;
  termFinalized: boolean;
  students: number;
  passed: number;
  average: number | null;
  passRate: number | null;
  outcomeAverage: number | null;
  measuredOutcomes: number;
  belowThreshold: number;
  improvements: number;
}
export interface OrgTotals {
  courseCount: number;
  completedCourseCount: number;
  students: number;
  average: number | null;
  passRate: number | null;
  outcomeAverage: number | null;
  belowThreshold: number;
  improvements: number;
}
export interface DepartmentReport {
  departmentId: number;
  departmentName: string;
  facultyName: string;
  year: string;
  semester: Semester | null;
  reportDate: string;
  courses: OrgCourseRow[];
  totals: OrgTotals;
}
export interface FacultyDepartment { departmentId: number; departmentName: string; headName: string | null; courses: OrgCourseRow[]; totals: OrgTotals }
export interface FacultyReport {
  facultyId: number;
  facultyName: string;
  year: string;
  semester: Semester | null;
  reportDate: string;
  departments: FacultyDepartment[];
  totals: OrgTotals;
}
