import { useQuery } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { BackupStatus } from "../../api/kabulTypes";
import { Alert, ErrorText, Spinner } from "../../components/ui";

const dt = (s: string) => new Date(s).toLocaleString("tr-TR", { dateStyle: "short", timeStyle: "short" });
const size = (b: number) => (b >= 1048576 ? `${(b / 1048576).toFixed(1)} MB` : `${Math.max(1, Math.round(b / 1024))} KB`);

/** [KABUL] Yedekler: son yedeklerin listesi ve eski yedek uyarısı. Geri yükleme arayüzden değil, geri-yukle.bat ile yapılır. */
export default function BackupsTab() {
  const q = useQuery({ queryKey: ["admin-backups"], queryFn: () => api.get<BackupStatus>("/admin/backups"), staleTime: 0 });
  const d = q.data;
  return (
    <div className="space-y-4">
      {q.isLoading && <Spinner />}
      <ErrorText error={q.error} />
      {d && d.warning && <Alert kind={d.available ? "warning" : "info"}>{d.warning}</Alert>}
      {d && d.available && !d.stale && d.lastBackupAt && (
        <Alert kind="success">Son yedek: {dt(d.lastBackupAt)} ({d.hoursSinceLast} saat önce).</Alert>
      )}
      {d && d.files.length > 0 && (
        <div className="card overflow-hidden">
          <div className="border-b border-stone-200 px-5 py-3"><h3>Son yedekler</h3></div>
          <div className="table-wrap">
            <table className="table">
              <thead><tr><th>Dosya</th><th>Tarih</th><th className="text-right">Boyut</th></tr></thead>
              <tbody>
                {d.files.map((f) => (
                  <tr key={f.name}>
                    <td className="font-mono text-sm">{f.name}</td>
                    <td className="text-sm text-stone-600">{dt(f.createdAt)}</td>
                    <td className="text-right tabular-nums">{size(f.sizeBytes)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
      <div className="card p-5">
        <h3 className="mb-2">Yedekleme ve geri yükleme</h3>
        <p className="mb-2 text-sm text-stone-600">
          Veritabanı her gün 02:30'da otomatik yedeklenir (yedekler klasörü, 14 gün saklanır). Anında yedek için sunucuda <b>yedekle.bat</b> çalıştırılır.
        </p>
        <p className="text-sm text-stone-600">{d?.restoreHelp ?? "Geri yükleme arayüzden yapılmaz; sunucuda geri-yukle.bat betiği kullanılır."}</p>
      </div>
    </div>
  );
}
