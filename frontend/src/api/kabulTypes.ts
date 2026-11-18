// [KABUL] Yedek bilgisi tipleri.
export interface BackupFile { name: string; sizeBytes: number; createdAt: string }
export interface BackupStatus {
  available: boolean;
  files: BackupFile[];
  lastBackupAt: string | null;
  hoursSinceLast: number | null;
  stale: boolean;
  warning: string | null;
  restoreHelp: string;
}
