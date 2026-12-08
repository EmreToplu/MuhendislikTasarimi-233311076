// [KABUL] Yedek bilgisi tipleri.
export type BackupKind = "Otomatik" | "Elle" | "GeriYuklemeOncesi" | "Yuklenen";
export interface BackupFile { name: string; sizeBytes: number; createdAt: string; kind: BackupKind }
export interface BackupSchedule { intervalHours: number; time: string; retentionDays: number }
export interface BackupStatus {
  available: boolean;
  files: BackupFile[];
  lastBackupAt: string | null;
  hoursSinceLast: number | null;
  stale: boolean;
  warning: string | null;
  restoreHelp: string;
  schedule: BackupSchedule;
  nextBackupAt: string | null;
}
