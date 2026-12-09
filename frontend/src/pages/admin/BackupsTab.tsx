import { useEffect, useMemo, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, download, setToken } from "../../api/client";
import type { BackupFile, BackupKind, BackupSchedule, BackupStatus } from "../../api/kabulTypes";
import { Alert, ErrorText, FileDrop, Modal, Spinner } from "../../components/ui";

const time = (s: string) => new Date(s).toLocaleTimeString("tr-TR", { hour: "2-digit", minute: "2-digit" });
const dateTime = (s: string) => new Date(s).toLocaleString("tr-TR", { day: "numeric", month: "long", hour: "2-digit", minute: "2-digit" });
const size = (b: number) => (b >= 1048576 ? `${(b / 1048576).toFixed(1)} MB` : `${Math.max(1, Math.round(b / 1024))} KB`);

const KIND: Record<BackupKind, { label: string; cls: string }> = {
  Otomatik: { label: "Otomatik", cls: "bg-stone-100 text-stone-600" },
  Elle: { label: "Elle", cls: "bg-orange-50 text-orange-700" },
  GeriYuklemeOncesi: { label: "Geri yükleme öncesi", cls: "bg-sky-50 text-sky-700" },
  Yuklenen: { label: "Yüklenen", cls: "bg-violet-50 text-violet-700" },
};

const INTERVALS = [
  { h: 6, label: "6 saatte bir" },
  { h: 12, label: "12 saatte bir" },
  { h: 24, label: "Her gün" },
  { h: 48, label: "2 günde bir" },
  { h: 168, label: "Haftada bir" },
];

function dayLabel(d: Date) {
  const today = new Date();
  const key = (x: Date) => x.toDateString();
  const yesterday = new Date(today);
  yesterday.setDate(today.getDate() - 1);
  if (key(d) === key(today)) return "Bugün";
  if (key(d) === key(yesterday)) return "Dün";
  return d.toLocaleDateString("tr-TR", { day: "numeric", month: "long", year: "numeric", weekday: "long" });
}

/** Geri yükleme sonrası oturum geçersiz olur; giriş sayfasına dönülür. */
function goToLogin() {
  setToken(null);
  window.location.href = "/giris";
}

/** [KABUL] Yedekler: solda işlemler (yedek al, dosyadan geri yükle, otomatik yedek ayarı), sağda gün gün yedek listesi. */
export default function BackupsTab() {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ["admin-backups"], queryFn: () => api.get<BackupStatus>("/admin/backups"), staleTime: 0 });
  const d = q.data;
  const refresh = () => qc.invalidateQueries({ queryKey: ["admin-backups"] });

  const create = useMutation({ mutationFn: () => api.post<BackupFile>("/admin/backups"), onSuccess: refresh });

  const [restoreTarget, setRestoreTarget] = useState<{ name: string; label: string; file?: File } | null>(null);
  const [restored, setRestored] = useState(false);
  const [upload, setUpload] = useState<File | null>(null);

  const groups = useMemo(() => {
    const m = new Map<string, BackupFile[]>();
    for (const f of d?.files ?? []) {
      const k = dayLabel(new Date(f.createdAt));
      m.set(k, [...(m.get(k) ?? []), f]);
    }
    return [...m.entries()];
  }, [d?.files]);

  if (q.isLoading) return <Spinner />;
  if (!d) return <ErrorText error={q.error} />;

  return (
    <div className="space-y-4">
      {d.warning && <Alert kind={d.available ? "warning" : "info"}>{d.warning}</Alert>}

      <div className="grid gap-4 lg:grid-cols-[20rem_1fr]">
        <div className="space-y-4">
          <div data-tour="yedek-al" className="card p-4">
            <button className="btn-primary w-full" disabled={!d.available || create.isPending} onClick={() => create.mutate()}>
              {create.isPending ? "Yedek alınıyor…" : "Şimdi yedek al"}
            </button>
            {create.isSuccess && <p className="mt-2 text-center text-xs text-emerald-600">Yedek alındı.</p>}
            <div className="mt-2"><ErrorText error={create.error} /></div>
          </div>

          <div data-tour="yedek-yukle" className="card space-y-3 p-4">
            <h3>Dosyadan geri yükle</h3>
            <FileDrop label=".dump dosyası" accept=".dump" file={upload} onFile={setUpload} />
            <button
              className="btn-outline w-full"
              disabled={!upload || !d.available}
              onClick={() => upload && setRestoreTarget({ name: upload.name, label: upload.name, file: upload })}
            >
              Geri yükle
            </button>
          </div>

          <ScheduleCard schedule={d.schedule} next={d.nextBackupAt} onSaved={refresh} />
        </div>

        <div data-tour="yedek-liste" className="card overflow-hidden">
          <div className="flex items-center justify-between border-b border-stone-200 px-5 py-3">
            <h3>Yedekler</h3>
            <span className="text-xs text-stone-500">{d.files.length} dosya</span>
          </div>
          {groups.length === 0 && <p className="px-5 py-8 text-center text-sm text-stone-500">Henüz yedek yok.</p>}
          {groups.map(([day, files]) => (
            <div key={day}>
              <div className="bg-stone-50 px-5 py-1.5 text-xs font-semibold uppercase tracking-wide text-stone-500">{day}</div>
              <ul className="divide-y divide-stone-100">
                {files.map((f) => (
                  <li key={f.name} className="flex items-center gap-3 px-5 py-2.5" title={f.name}>
                    <span className="w-12 font-medium tabular-nums text-stone-900">{time(f.createdAt)}</span>
                    <span className={`rounded-full px-2 py-0.5 text-xs font-medium ${KIND[f.kind]?.cls ?? KIND.Otomatik.cls}`}>
                      {KIND[f.kind]?.label ?? f.kind}
                    </span>
                    <span className="ml-auto text-sm tabular-nums text-stone-500">{size(f.sizeBytes)}</span>
                    <button
                      className="rounded p-1.5 text-stone-500 hover:bg-stone-100 hover:text-stone-800"
                      title="İndir"
                      aria-label="İndir"
                      onClick={() => download(`/admin/backups/${encodeURIComponent(f.name)}/download`, f.name)}
                    >
                      <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.8} strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4">
                        <path d="M12 4v12m0 0-4-4m4 4 4-4M4 18v1a1 1 0 0 0 1 1h14a1 1 0 0 0 1-1v-1" />
                      </svg>
                    </button>
                    <button
                      className="btn-outline btn-sm"
                      disabled={!d.available}
                      onClick={() => setRestoreTarget({ name: f.name, label: dateTime(f.createdAt) })}
                    >
                      Geri yükle
                    </button>
                  </li>
                ))}
              </ul>
            </div>
          ))}
        </div>
      </div>

      {restoreTarget && (
        <RestoreModal
          target={restoreTarget}
          onClose={() => setRestoreTarget(null)}
          onDone={() => {
            setRestoreTarget(null);
            setUpload(null);
            setRestored(true);
          }}
        />
      )}

      <Modal open={restored} title="Geri yüklendi" onClose={goToLogin} footer={<button className="btn-primary" onClick={goToLogin}>Giriş yap</button>}>
        <p className="text-sm text-stone-700">Veriler yedekteki hâline döndü. Devam etmek için yeniden giriş yapın.</p>
      </Modal>
    </div>
  );
}

function ScheduleCard({ schedule, next, onSaved }: { schedule: BackupSchedule; next: string | null; onSaved: () => void }) {
  const [form, setForm] = useState(schedule);
  useEffect(() => setForm(schedule), [schedule]);
  const save = useMutation({ mutationFn: () => api.put<BackupSchedule>("/admin/backups/schedule", form), onSuccess: onSaved });
  const dirty = form.intervalHours !== schedule.intervalHours || form.time !== schedule.time || form.retentionDays !== schedule.retentionDays;

  return (
    <div data-tour="yedek-oto" className="card space-y-3 p-4">
      <h3>Otomatik yedek</h3>
      <div className="grid grid-cols-2 gap-2">
        <label className="col-span-2 block text-sm">
          <span className="mb-1 block text-stone-600">Sıklık</span>
          <select className="input" value={form.intervalHours} onChange={(e) => setForm({ ...form, intervalHours: Number(e.target.value) })}>
            {INTERVALS.map((i) => <option key={i.h} value={i.h}>{i.label}</option>)}
          </select>
        </label>
        <label className="block text-sm">
          <span className="mb-1 block text-stone-600">Saat</span>
          <input type="time" className="input" value={form.time} onChange={(e) => setForm({ ...form, time: e.target.value })} />
        </label>
        <label className="block text-sm">
          <span className="mb-1 block text-stone-600">Saklama (gün)</span>
          <input
            type="number"
            min={1}
            max={365}
            className="input"
            value={form.retentionDays}
            onChange={(e) => setForm({ ...form, retentionDays: Number(e.target.value) })}
          />
        </label>
      </div>
      {dirty && (
        <button className="btn-primary w-full" disabled={save.isPending || !form.time} onClick={() => save.mutate()}>
          Kaydet
        </button>
      )}
      <ErrorText error={save.error} />
      {next && !dirty && <p className="text-xs text-stone-500">Sonraki: {dateTime(next)}</p>}
    </div>
  );
}

const CONFIRM = "GERİ YÜKLE";

function RestoreModal({ target, onClose, onDone }: { target: { name: string; label: string; file?: File }; onClose: () => void; onDone: () => void }) {
  const [text, setText] = useState("");
  const run = useMutation({
    mutationFn: () => {
      if (target.file) {
        const fd = new FormData();
        fd.append("file", target.file);
        fd.append("restore", "true");
        return api.post("/admin/backups/upload", fd);
      }
      return api.post(`/admin/backups/${encodeURIComponent(target.name)}/restore`);
    },
    onSuccess: onDone,
  });
  const ok = text.trim().toLocaleUpperCase("tr-TR") === CONFIRM;

  return (
    <Modal
      open
      title="Yedeği geri yükle"
      onClose={() => !run.isPending && onClose()}
      footer={
        <>
          <button className="btn-outline" disabled={run.isPending} onClick={onClose}>Vazgeç</button>
          <button className="btn-danger" disabled={!ok || run.isPending} onClick={() => run.mutate()}>
            {run.isPending ? "Geri yükleniyor…" : "Geri yükle"}
          </button>
        </>
      }
    >
      <div className="space-y-3 text-sm text-stone-700">
        <p><b>{target.label}</b> yedeği geri yüklenecek. Şu anki veriler önce yedeklenir. Herkesin oturumu kapanır.</p>
        <label className="block">
          <span className="mb-1 block text-stone-600">Onay için <b>{CONFIRM}</b> yazın</span>
          <input className="input" value={text} onChange={(e) => setText(e.target.value)} autoFocus disabled={run.isPending} />
        </label>
        <ErrorText error={run.error} />
      </div>
    </Modal>
  );
}
