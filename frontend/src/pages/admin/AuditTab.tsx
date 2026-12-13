import { Fragment, useEffect, useRef, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api, download } from "../../api/client";
import type { AuditFilters, AuditLog, Paged } from "../../api/rolesTypes";
import { ErrorText, Spinner } from "../../components/ui";
import { errorText, useToast } from "../../components/feedback";
import { auditActionLabel, auditEntityLabel } from "../../lib/labels";

const dt = (s: string) => new Date(s).toLocaleString("tr-TR", { dateStyle: "short", timeStyle: "medium" });

/** Kapsam: hangi süzgeçlerin gösterileceğini belirler (görülen kayıtları sunucu kullanıcının rolüne göre zaten sınırlar). */
export type AuditScopeKind = "dean" | "head" | "instructor" | "assistant";

/**
 * [KAYIT] İşlem kayıtları: tarih aralığı, kullanıcı arama, işlem türü, ders (başkan, öğretim elemanı) ve bölüm (dekan) süzgeçleri,
 * sayfalama, satır ayrıntısı ve CSV/Excel indirme. Rol bağımsızdır; uç `/audit` kullanıcının kapsamını kendisi uygular.
 */
export default function AuditTab({ scope = "dean" }: { scope?: AuditScopeKind }) {
  const showUser = scope !== "assistant";
  const showCourse = scope === "head" || scope === "instructor";
  const showDept = scope === "dean";
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  const [user, setUser] = useState("");
  const [action, setAction] = useState("");
  const [courseId, setCourseId] = useState("");
  const [deptId, setDeptId] = useState("");
  const [page, setPage] = useState(1);
  const [openId, setOpenId] = useState<number | null>(null);
  const pageSize = 20;

  const filterQs = () => {
    const q = new URLSearchParams();
    if (from) q.set("from", from);
    if (to) q.set("to", to);
    if (showUser && user.trim()) q.set("user", user.trim());
    if (action) q.set("action", action);
    if (showCourse && courseId) q.set("courseId", courseId);
    if (showDept && deptId) q.set("departmentId", deptId);
    return q;
  };
  const qs = filterQs();
  qs.set("page", String(page));
  qs.set("pageSize", String(pageSize));

  const logs = useQuery({
    queryKey: ["audit", from, to, user.trim(), action, courseId, deptId, page],
    queryFn: () => api.get<Paged<AuditLog>>(`/audit?${qs.toString()}`),
    placeholderData: (prev) => prev,
  });
  const filters = useQuery({ queryKey: ["audit-filters"], queryFn: () => api.get<AuditFilters>("/audit/filters") });

  const filter = (fn: () => void) => { fn(); setPage(1); };
  const totalPages = logs.data ? Math.max(1, Math.ceil(logs.data.total / logs.data.pageSize)) : 1;
  const clear = () => { setFrom(""); setTo(""); setUser(""); setAction(""); setCourseId(""); setDeptId(""); setPage(1); };
  const actionOptions = filters.data?.actions ?? Object.entries(auditActionLabel).map(([value, label]) => ({ value, label }));

  return (
    <div className="card p-6">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2>İşlem kayıtları</h2>
          <p className="mt-1 text-sm text-stone-600">
            Kim, ne zaman, hangi derste ne yaptı. Eski ve yeni değerler satıra tıklayınca görünür.
          </p>
        </div>
        <DownloadMenu query={filterQs} />
      </div>

      <div data-tour="islem-filtre" className="mt-4 grid gap-3 sm:grid-cols-2 lg:grid-cols-6">
        <div>
          <label className="label">Başlangıç tarihi</label>
          <input type="date" className="input" value={from} onChange={(e) => filter(() => setFrom(e.target.value))} />
        </div>
        <div>
          <label className="label">Bitiş tarihi</label>
          <input type="date" className="input" value={to} onChange={(e) => filter(() => setTo(e.target.value))} />
        </div>
        {showUser && (
          <div>
            <label className="label">Kullanıcı</label>
            <input className="input" placeholder="Ad ara…" value={user} onChange={(e) => filter(() => setUser(e.target.value))} />
          </div>
        )}
        <div>
          <label className="label">İşlem</label>
          <select className="input" value={action} onChange={(e) => filter(() => setAction(e.target.value))}>
            <option value="">Tümü</option>
            {actionOptions.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
          </select>
        </div>
        {showCourse && (
          <div>
            <label className="label">Ders</label>
            <select className="input" value={courseId} onChange={(e) => filter(() => setCourseId(e.target.value))}>
              <option value="">Tümü</option>
              {(filters.data?.courses ?? []).map((c) => <option key={c.id} value={c.id}>{c.label}</option>)}
            </select>
          </div>
        )}
        {showDept && (
          <div>
            <label className="label">Bölüm</label>
            <select className="input" value={deptId} onChange={(e) => filter(() => setDeptId(e.target.value))}>
              <option value="">Tümü</option>
              {(filters.data?.departments ?? []).map((d) => <option key={d.id} value={d.id}>{d.label}</option>)}
            </select>
          </div>
        )}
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
                <tr><th>Tarih</th><th>Kullanıcı</th><th>İşlem</th><th>Kayıt</th><th>Açıklama</th><th className="text-right">Ayrıntı</th></tr>
              </thead>
              <tbody>
                {logs.data!.items.map((l) => {
                  const canOpen = (l.details?.length ?? 0) > 0 || !!l.ip;
                  const open = openId === l.id;
                  const toggle = () => canOpen && setOpenId(open ? null : l.id);
                  return (
                  <Fragment key={l.id}>
                    <tr className={canOpen ? `cursor-pointer transition ${open ? "row-open" : "hover:bg-orange-50"}` : ""} onClick={toggle}>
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
                        {l.courseName && l.courseName !== l.entityName && !l.entityName?.startsWith(l.courseName) && <div className="text-xs text-stone-500">{l.courseName}</div>}
                      </td>
                      <td className="max-w-xs truncate text-xs text-stone-600" title={l.reason ?? ""}>{l.reason ?? "—"}</td>
                      <td className="text-right">
                        {canOpen && (
                          <button className={`btn-sm ${open ? "btn bg-white text-orange-700 hover:bg-orange-50" : "btn-outline"}`} aria-expanded={open}
                            onClick={(e) => { e.stopPropagation(); toggle(); }}>
                            {open ? "Gizle" : "Göster"}
                          </button>
                        )}
                      </td>
                    </tr>
                    {open && (
                      <tr>
                        <td colSpan={6} className="row-detail">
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

/** "İndir" menüsü: CSV (Excel Türkçe için ; ayraçlı) ve Excel; geçerli süzgeçlerle, en çok 50.000 satır. */
function DownloadMenu({ query }: { query: () => URLSearchParams }) {
  const toast = useToast();
  const [open, setOpen] = useState(false);
  const [busy, setBusy] = useState<string | null>(null);
  const box = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!open) return;
    const close = (ev: MouseEvent) => { if (box.current && !box.current.contains(ev.target as Node)) setOpen(false); };
    const key = (ev: KeyboardEvent) => ev.key === "Escape" && setOpen(false);
    document.addEventListener("mousedown", close);
    document.addEventListener("keydown", key);
    return () => { document.removeEventListener("mousedown", close); document.removeEventListener("keydown", key); };
  }, [open]);

  const get = async (format: "csv" | "xlsx") => {
    setBusy(format);
    try {
      const q = query();
      q.set("format", format);
      const d = new Date();
      const stamp = `${d.getFullYear()}${String(d.getMonth() + 1).padStart(2, "0")}${String(d.getDate()).padStart(2, "0")}`;
      await download(`/audit/export?${q.toString()}`, `islem-kayitlari-${stamp}.${format}`);
      setOpen(false);
    } catch (e) {
      toast.error(errorText(e));
    } finally {
      setBusy(null);
    }
  };

  return (
    <div ref={box} data-tour="islem-indir" className="relative">
      <button className="btn-secondary" onClick={() => setOpen((o) => !o)} aria-haspopup="menu" aria-expanded={open}>
        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4">
          <path d="M12 3v12m0 0 4-4m-4 4-4-4M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-2" />
        </svg>
        İndir
      </button>
      {open && (
        <div role="menu" className="absolute right-0 z-40 mt-2 w-44 rounded-xl border border-stone-200 bg-white p-1.5 shadow-xl shadow-stone-900/10">
          {([["csv", "CSV"], ["xlsx", "Excel"]] as const).map(([k, name]) => (
            <button key={k} role="menuitem" disabled={busy !== null} onClick={() => get(k)}
              className="block w-full rounded-lg px-3 py-2 text-left text-sm text-stone-800 hover:bg-stone-50 disabled:opacity-50">
              {busy === k ? "Hazırlanıyor…" : name}
            </button>
          ))}
        </div>
      )}
    </div>
  );
}
