import { Fragment, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { AuditLog, Paged } from "../../api/rolesTypes";
import { ErrorText, Spinner } from "../../components/ui";
import { auditActionLabel, auditEntityLabel } from "../../lib/labels";

const dt = (s: string) => new Date(s).toLocaleString("tr-TR", { dateStyle: "short", timeStyle: "medium" });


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

      <div data-tour="islem-filtre" className="mt-4 grid gap-3 sm:grid-cols-2 lg:grid-cols-6">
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
          <div data-tour="islem-tablo" className="mt-3 overflow-x-auto">
            <table className="table">
              <thead>
                <tr><th>Tarih</th><th>Kullanıcı</th><th>İşlem</th><th>Varlık</th><th>Açıklama</th><th className="text-right">Ayrıntı</th></tr>
              </thead>
              <tbody>
                {logs.data!.items.map((l) => {
                  const canOpen = (l.details?.length ?? 0) > 0 || !!l.ip;
                  const open = openId === l.id;
                  const toggle = () => canOpen && setOpenId(open ? null : l.id);
                  return (
                  <Fragment key={l.id}>
                    <tr className={canOpen ? `cursor-pointer ${open ? "bg-orange-50/60" : "hover:bg-stone-50"}` : ""} onClick={toggle}>
                      <td className="whitespace-nowrap text-xs">{dt(l.at)}</td>
                      <td>{l.userName}</td>
                      <td>
                        <span className={`badge ${l.action === "LoginFailed" ? "bg-red-100 text-red-700" : "bg-stone-100 text-stone-700"}`}>
                          {auditActionLabel[l.action] ?? l.action}
                        </span>
                      </td>
                      <td className="max-w-sm text-sm">
                        <div className="text-[11px] font-medium uppercase tracking-wide text-stone-400">{auditEntityLabel[l.entity] ?? l.entity}</div>
                        {l.entityName && <div className="break-words text-stone-800">{l.entityName}</div>}
                      </td>
                      <td className="max-w-xs truncate text-xs text-stone-600" title={l.reason ?? ""}>{l.reason ?? "—"}</td>
                      <td className="text-right">
                        {canOpen && (
                          <button className={`${open ? "btn-primary" : "btn-outline"} btn-sm`} aria-expanded={open}
                            onClick={(e) => { e.stopPropagation(); toggle(); }}>
                            {open ? "Gizle" : "Göster"}
                          </button>
                        )}
                      </td>
                    </tr>
                    {open && (
                      <tr>
                        <td colSpan={6} className="bg-stone-50">
                          <Details rows={l.details ?? []} />
                          {l.ip && <p className="mt-2 text-xs text-stone-500">İşlemin yapıldığı bilgisayarın IP adresi: {l.ip}</p>}
                        </td>
                      </tr>
                    )}
                  </Fragment>
                  );
                })}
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

/** Ayrıntı: alan, önceki ve yeni değer. Yalnızca bir taraf varsa tek değer sütunu; değişen satırlar vurgulanır. */
function Details({ rows }: { rows: { label: string; old: string | null; new: string | null }[] }) {
  if (rows.length === 0) return null;
  const hasOld = rows.some((r) => r.old !== null);
  const hasNew = rows.some((r) => r.new !== null);
  const both = hasOld && hasNew;
  return (
    <div className="overflow-hidden rounded-lg bg-white text-sm ring-1 ring-stone-200">
      <table className="w-full">
        {both && (
          <thead className="bg-stone-50 text-left text-xs text-stone-500">
            <tr><th className="w-56 px-3 py-1.5 font-medium" /><th className="px-3 py-1.5 font-medium">Önceki</th><th className="px-3 py-1.5 font-medium">Yeni</th></tr>
          </thead>
        )}
        <tbody className="divide-y divide-stone-100">
          {rows.map((r, i) => {
            const changed = both && r.old !== r.new;
            return (
              <tr key={i} className={changed ? "bg-orange-50/60" : ""}>
                <td className="w-56 px-3 py-1.5 align-top text-stone-500">{r.label}</td>
                {both ? (
                  <>
                    <td className="whitespace-pre-line break-words px-3 py-1.5 align-top text-stone-600">{r.old ?? "—"}</td>
                    <td className={`whitespace-pre-line break-words px-3 py-1.5 align-top ${changed ? "font-medium text-stone-900" : "text-stone-600"}`}>{r.new ?? "—"}</td>
                  </>
                ) : (
                  <td className="whitespace-pre-line break-words px-3 py-1.5 align-top text-stone-800">{(hasNew ? r.new : r.old) ?? "—"}</td>
                )}
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}
