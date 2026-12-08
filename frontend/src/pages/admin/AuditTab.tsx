import { Fragment, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { AuditLog, Paged } from "../../api/rolesTypes";
import { ErrorText, Spinner } from "../../components/ui";
import { auditActionLabel, auditEntityLabel } from "../../lib/labels";

const dt = (s: string) => new Date(s).toLocaleString("tr-TR", { dateStyle: "short", timeStyle: "medium" });

/** JSON metnini okunur kısa özete çevirir. */
function pretty(v: string | null): string {
  if (!v) return "—";
  try {
    return JSON.stringify(JSON.parse(v), null, 2);
  } catch {
    return v;
  }
}

/** [ROLLER] İşlem kayıtları: tarih, kullanıcı, işlem, varlık filtresi ve sayfalama. Bölüm başkanı yalnızca kendi bölümünün kayıtlarını görür. */
export default function AuditTab() {
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  const [user, setUser] = useState("");
  const [action, setAction] = useState("");
  const [entity, setEntity] = useState("");
  const [page, setPage] = useState(1);
  const [openId, setOpenId] = useState<number | null>(null);
  const pageSize = 20;

  const qs = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
  if (from) qs.set("from", from);
  if (to) qs.set("to", to);
  if (user.trim()) qs.set("user", user.trim());
  if (action) qs.set("action", action);
  if (entity) qs.set("entity", entity);

  const logs = useQuery({
    queryKey: ["audit", from, to, user.trim(), action, entity, page],
    queryFn: () => api.get<Paged<AuditLog>>(`/admin/audit?${qs.toString()}`),
    placeholderData: (prev) => prev,
  });

  const filter = (fn: () => void) => { fn(); setPage(1); };
  const totalPages = logs.data ? Math.max(1, Math.ceil(logs.data.total / logs.data.pageSize)) : 1;
  const clear = () => { setFrom(""); setTo(""); setUser(""); setAction(""); setEntity(""); setPage(1); };

  return (
    <div className="card p-6">
      <h2>İşlem kayıtları</h2>
      <p className="mt-1 text-sm text-stone-600">
        Kullanıcı, rol, şifre, yardımcı atama, dönem ve bölüm başkanı işlemleri ile başarısız giriş denemeleri burada saklanır.
      </p>

      <div className="mt-4 grid gap-3 sm:grid-cols-2 lg:grid-cols-6">
        <div>
          <label className="label">Başlangıç tarihi</label>
          <input type="date" className="input" value={from} onChange={(e) => filter(() => setFrom(e.target.value))} />
        </div>
        <div>
          <label className="label">Bitiş tarihi</label>
          <input type="date" className="input" value={to} onChange={(e) => filter(() => setTo(e.target.value))} />
        </div>
        <div>
          <label className="label">Kullanıcı</label>
          <input className="input" placeholder="Ad ara…" value={user} onChange={(e) => filter(() => setUser(e.target.value))} />
        </div>
        <div>
          <label className="label">İşlem</label>
          <select className="input" value={action} onChange={(e) => filter(() => setAction(e.target.value))}>
            <option value="">Tümü</option>
            {Object.entries(auditActionLabel).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </select>
        </div>
        <div>
          <label className="label">Varlık</label>
          <select className="input" value={entity} onChange={(e) => filter(() => setEntity(e.target.value))}>
            <option value="">Tümü</option>
            {Object.entries(auditEntityLabel).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </select>
        </div>
        <div className="flex items-end">
          <button className="btn-outline w-full" onClick={clear}>Süzgeçleri temizle</button>
        </div>
      </div>

      <div className="mt-4"><ErrorText error={logs.error} /></div>
      {logs.isLoading ? <Spinner /> : (
        <>
          <div className="mt-3 overflow-x-auto">
            <table className="table">
              <thead>
                <tr><th>Tarih</th><th>Kullanıcı</th><th>İşlem</th><th>Varlık</th><th>Açıklama</th><th className="text-right">Ayrıntı</th></tr>
              </thead>
              <tbody>
                {logs.data!.items.map((l) => (
                  <Fragment key={l.id}>
                    <tr>
                      <td className="whitespace-nowrap text-xs">{dt(l.at)}</td>
                      <td>{l.userName}</td>
                      <td>
                        <span className={`badge ${l.action === "LoginFailed" ? "bg-red-100 text-red-700" : "bg-stone-100 text-stone-700"}`}>
                          {auditActionLabel[l.action] ?? l.action}
                        </span>
                      </td>
                      <td className="text-xs">{auditEntityLabel[l.entity] ?? l.entity}{l.entityId ? <span className="ml-1 font-mono text-stone-500">#{l.entityId}</span> : null}</td>
                      <td className="max-w-xs truncate text-xs text-stone-600" title={l.reason ?? ""}>{l.reason ?? "—"}</td>
                      <td className="text-right">
                        {(l.oldValue || l.newValue) && (
                          <button className="btn-outline btn-sm" onClick={() => setOpenId(openId === l.id ? null : l.id)}>
                            {openId === l.id ? "Gizle" : "Göster"}
                          </button>
                        )}
                      </td>
                    </tr>
                    {openId === l.id && (
                      <tr>
                        <td colSpan={6} className="bg-stone-50">
                          <div className="grid gap-3 text-xs md:grid-cols-2">
                            <div><div className="mb-1 font-medium text-stone-500">Eski değer</div><pre className="overflow-x-auto whitespace-pre-wrap rounded-lg bg-white p-2 ring-1 ring-stone-200">{pretty(l.oldValue)}</pre></div>
                            <div><div className="mb-1 font-medium text-stone-500">Yeni değer</div><pre className="overflow-x-auto whitespace-pre-wrap rounded-lg bg-white p-2 ring-1 ring-stone-200">{pretty(l.newValue)}</pre></div>
                          </div>
                          {l.ip && <p className="mt-2 text-xs text-stone-500">IP: {l.ip}</p>}
                        </td>
                      </tr>
                    )}
                  </Fragment>
                ))}
                {logs.data!.items.length === 0 && <tr><td colSpan={6} className="py-8 text-center text-stone-500">Kayıt bulunamadı.</td></tr>}
              </tbody>
            </table>
          </div>
          <div className="mt-4 flex items-center justify-between text-sm text-stone-600">
            <span>Toplam {logs.data!.total} kayıt</span>
            <div className="flex items-center gap-2">
              <button className="btn-outline btn-sm" disabled={page <= 1} onClick={() => setPage((p) => p - 1)}>‹ Önceki</button>
              <span>Sayfa {page} / {totalPages}</span>
              <button className="btn-outline btn-sm" disabled={page >= totalPages} onClick={() => setPage((p) => p + 1)}>Sonraki ›</button>
            </div>
          </div>
        </>
      )}
    </div>
  );
}
