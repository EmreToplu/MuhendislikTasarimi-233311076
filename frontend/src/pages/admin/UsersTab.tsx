import { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { AdminCourse, AdminUser, UserRole } from "../../api/types";
import type { Department } from "../../api/rolesTypes"; // [ROLLER]
import { TempPasswordModal, isExpired } from "../../components/TempPasswordModal";
import { useAuth } from "../../auth/AuthContext";
import { Alert, ErrorText, Modal, Spinner } from "../../components/ui";
import { displayName, roleLabel, semesterLabel } from "../../lib/labels";
import { TITLES } from "../../components/CourseFormModal";

/** Bölüm başkanının açabileceği hesap türleri. Bölüm başkanlığını Dekanlık atar. */
const ROLES: UserRole[] = ["Instructor", "Assistant"]; // [ROLLER]
const roleBadge: Record<UserRole, string> = {
  Dean: "bg-brand-dark text-white",
  Instructor: "bg-stone-200 text-stone-700",
  DepartmentHead: "bg-orange-100 text-orange-800",
  Assistant: "bg-sky-50 text-sky-700",
};

/** Kullanıcı işlemleri: yeni kullanıcı, düzenleme (ders atama dahil), silme, yetkilendirme. */
export default function UsersTab() {
  const qc = useQueryClient();
  const { user: me, refreshUser } = useAuth();
  // [ROLLER] Hesapları yalnızca bölüm başkanı yönetir; yalnızca kendi bölümündeki öğretim elemanı ve yardımcı hesapları (sunucu süzer).
  const users = useQuery({ queryKey: ["admin-users"], queryFn: () => api.get<AdminUser[]>("/admin/users") });
  const courses = useQuery({ queryKey: ["admin-courses"], queryFn: () => api.get<AdminCourse[]>("/admin/courses") });
  const departments = useQuery({ queryKey: ["org-departments"], queryFn: () => api.get<Department[]>("/organization/departments") });
  const deptName = (id?: number | null) => departments.data?.find((d) => d.id === id)?.name ?? "—";
  type TempInfo = { name: string; password: string; expiresAt?: string | null; expired?: boolean; userId?: number };
  const [temp, setTemp] = useState<TempInfo | null>(null); // [ROLLER] şifre değiştirilene kadar yeniden açılabilir
  const [tempError, setTempError] = useState<string | null>(null);
  const showTemp = useMutation({
    mutationFn: (u: AdminUser): Promise<TempInfo> => isExpired(u.tempPasswordExpiresAt)
      ? Promise.resolve({ name: displayName(u), password: "", expired: true, userId: u.id }) // [SIFRE] süresi dolmuş: şifre gösterilmez
      : api.get<{ password: string; expiresAt?: string | null }>(`/admin/users/${u.id}/temp-password`)
        .then((r) => ({ name: displayName(u), password: r.password, expiresAt: r.expiresAt, userId: u.id })),
    onSuccess: (r) => { setTempError(null); setTemp(r); },
    onError: (e) => setTempError(e instanceof Error ? e.message : "Geçici şifre alınamadı."),
  });
  // [SIFRE] Yeni geçici şifre üret (süresi dolmuş ya da kaybolmuş şifre için)
  const regenerate = useMutation({
    mutationFn: (t: TempInfo) => api.post<{ password: string; expiresAt?: string | null }>(`/admin/users/${t.userId}/reset-password`)
      .then((r): TempInfo => ({ name: t.name, password: r.password, expiresAt: r.expiresAt, userId: t.userId })),
    onSuccess: (r) => { setTempError(null); setTemp(r); qc.invalidateQueries({ queryKey: ["admin-users"] }); },
    onError: (e) => setTempError(e instanceof Error ? e.message : "Yeni geçici şifre üretilemedi."),
  });

  const [creating, setCreating] = useState(false);
  const [editing, setEditing] = useState<AdminUser | null>(null);
  const [deleting, setDeleting] = useState<AdminUser | null>(null);
  const [info, setInfo] = useState<string | null>(null);
  const [q, setQ] = useState("");

  const refresh = () => qc.invalidateQueries({ queryKey: ["admin-users"] });

  const activate = useMutation({ mutationFn: (id: number) => api.post(`/admin/users/${id}/activate`), onSuccess: refresh });

  if (users.isLoading) return <Spinner />;
  const list = users.data!.filter((u) => !q || `${displayName(u)} ${u.email} ${u.staffNo}`.toLocaleLowerCase("tr").includes(q.toLocaleLowerCase("tr")));

  return (
    <div className="card p-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h2>Kullanıcı işlemleri</h2>
          <p className="mt-1 text-sm text-stone-600">
            Kurumsal kimlik servisi yokken bölümünüzdeki öğretim elemanı ve yardımcı hesaplarını ekleyin, düzenleyin ve derslerini atayın. Kullanıcı ilk girişte şifresini değiştirene kadar geçici şifresini "Şifre bekliyor" etiketine tıklayarak görebilirsiniz.
          </p>
        </div>
        <div className="flex gap-2">
          <input className="input w-56" placeholder="Ara…" value={q} onChange={(e) => setQ(e.target.value)} />
          <button data-tour="kullanici-ekle" className="btn-gold" onClick={() => setCreating(true)}>+ Yeni kullanıcı ekle</button>
        </div>
      </div>

      <div className="mt-4 space-y-2">
        {info && <Alert kind="success">{info}</Alert>}
        {tempError && <Alert kind="warning">{tempError}</Alert>}
        <ErrorText error={users.error || activate.error} />
      </div>

      <div data-tour="kullanici-tablo" className="mt-3 overflow-x-auto">
        <table className="table">
          <thead>
            <tr>
              <th>Ad Soyad</th>
              <th>E-posta</th>
              <th>Personel No</th>
              <th>Bölüm</th>
              <th>Ders</th>
              <th>Yetki</th>
              <th className="text-right">İşlem</th>
            </tr>
          </thead>
          <tbody>
            {list.map((u) => (
              <tr key={u.id} className={u.isActive ? "" : "opacity-60"}>
                <td className="font-medium">
                  {u.title && <span className="mr-1 text-stone-500">{u.title}</span>}{u.fullName}
                  {!u.isActive && <span className="badge ml-2 bg-stone-200 text-stone-600">Pasif</span>}
                  {u.mustChangePassword && u.isActive && (u.hasTempPassword ? (
                    <button type="button" className="badge ml-2 bg-amber-100 text-amber-800 hover:bg-amber-200" disabled={showTemp.isPending}
                      title="Geçici şifreyi göster" onClick={() => showTemp.mutate(u)}>
                      {isExpired(u.tempPasswordExpiresAt) ? "Şifre süresi doldu" : "Şifre bekliyor"}</button>
                  ) : (
                    <span className="badge ml-2 bg-amber-100 text-amber-800" title="İlk girişte şifre değiştirecek">Şifre bekliyor</span>
                  ))}
                </td>
                <td>{u.email}</td>
                <td className="font-mono">{u.staffNo}</td>
                <td className="text-xs text-stone-600">{deptName(u.departmentId)}</td>
                <td>{u.role === "Dean" ? "—" : u.courseIds.length}</td>
                <td>
                  <span className={`badge ${roleBadge[u.role]}`}>{roleLabel[u.role]}{u.id === me?.id && " (siz)"}</span>
                </td>
                <td className="text-right">
                  <div className="flex justify-end gap-2">
                    {!u.isActive && <button className="btn-outline btn-sm" onClick={() => activate.mutate(u.id)}>Etkinleştir</button>}
                    <button className="btn-outline btn-sm" onClick={() => setEditing(u)}>Düzenle</button>
                    {u.id !== me?.id && <button className="btn-danger btn-sm" onClick={() => setDeleting(u)}>Sil</button>}
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <UserFormModal open={creating} onClose={() => setCreating(false)} courses={courses.data ?? []}
        onSaved={(msg, t) => { setInfo(msg); if (t) setTemp(t); refresh(); }} />
      {editing && (
        <UserFormModal open user={editing} onClose={() => setEditing(null)} courses={courses.data ?? []}
          onSaved={(msg) => { setInfo(msg); refresh(); if (editing?.id === me?.id) void refreshUser(); }} />
      )}
      <TempPasswordModal open={temp !== null} name={temp?.name ?? ""} password={temp?.password ?? ""} expiresAt={temp?.expiresAt} expired={temp?.expired}
        busy={regenerate.isPending} onRegenerate={temp?.userId ? () => regenerate.mutate(temp) : undefined} onClose={() => setTemp(null)} />
      <DeleteModal user={deleting} onClose={() => setDeleting(null)} onDone={(msg) => { setInfo(msg); refresh(); }} />
    </div>
  );
}

function UserFormModal({ open, user, courses, onClose, onSaved }: {
  open: boolean;
  user?: AdminUser;
  courses: AdminCourse[];
  onClose: () => void;
  onSaved: (msg: string, temp?: { name: string; password: string; expiresAt?: string | null; userId?: number }) => void;
}) {
  const [fullName, setFullName] = useState(user?.fullName ?? "");
  const [email, setEmail] = useState(user?.email ?? "");
  const [staffNo, setStaffNo] = useState(user?.staffNo ?? "");
  const [title, setTitle] = useState(user?.title ?? "");
  const [role, setRole] = useState<UserRole>(user?.role ?? "Instructor");
  const [departmentId, setDepartmentId] = useState<string>(user?.departmentId ? String(user.departmentId) : "");
  const [courseIds, setCourseIds] = useState<Set<number>>(new Set(user?.courseIds ?? []));
  const [courseFilter, setCourseFilter] = useState("");
  // Zorunlu alan eksikse Kaydet pasif kalmaz; basınca neyin eksik olduğu yazılır.
  const [tried, setTried] = useState(false);
  const missing = [
    !fullName.trim() && "ad soyad",
    !email.trim() && "e-posta",
    !staffNo.trim() && "personel numarası",
    !user && role === "DepartmentHead" && !departmentId && "bölüm",
  ].filter(Boolean) as string[];
  const badEmail = !!email.trim() && !/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(email.trim());
  const submit = () => { setTried(true); if (missing.length === 0 && !badEmail) save.mutate(); };

  const save = useMutation({
    mutationFn: async () => {
      const body = { fullName, email, staffNo, role, title, departmentId: null };
      if (user) {
        await api.put(`/admin/users/${user.id}`, body);
        if (user.role !== "Dean") await api.put(`/admin/users/${user.id}/courses`, { courseIds: [...courseIds] });
        return `${displayName({ title, fullName })} güncellendi.`;
      }
      const res = await api.post<{ user: AdminUser; initialPassword: string; expiresAt?: string | null }>("/admin/users", body);
      if (role !== "Dean" && courseIds.size > 0) await api.put(`/admin/users/${res.user.id}/courses`, { courseIds: [...courseIds] });
      return { msg: `${displayName({ title, fullName })} eklendi. Geçici şifre bir kez gösterilir; ilk girişte değiştirmesi istenecek.`,
        temp: { name: displayName({ title, fullName }), password: res.initialPassword, expiresAt: res.expiresAt, userId: res.user.id } };
    },
    onSuccess: (res) => {
      if (typeof res === "string") onSaved(res);
      else onSaved(res.msg, res.temp);
      if (!user) {
        setFullName(""); setEmail(""); setStaffNo(""); setTitle(""); setRole("Instructor"); setCourseIds(new Set()); setDepartmentId(""); setTried(false);
      }
      onClose();
    },
  });

  const showCourses = (user ? user.role : role) !== "Dean";
  const filtered = courses.filter((c) => !courseFilter || `${c.code} ${c.name}`.toLocaleLowerCase("tr").includes(courseFilter.toLocaleLowerCase("tr")));

  return (
    <Modal open={open} title={user ? "Kullanıcıyı düzenle" : "Yeni kullanıcı ekle"} onClose={onClose} wide
      footer={
        <>
          <button className="btn-outline" onClick={onClose}>Vazgeç</button>
          <button className="btn-primary" disabled={save.isPending} onClick={submit}>{save.isPending ? "Kaydediliyor…" : "Kaydet"}</button>
        </>
      }>
      <div className="space-y-4">
        <div className="grid gap-3 sm:grid-cols-2">
          <div>
            <label className="label">Unvan</label>
            <select className="input" value={title} onChange={(e) => setTitle(e.target.value)}>
              <option value="">—</option>
              {TITLES.map((t) => <option key={t}>{t}</option>)}
            </select>
          </div>
          <div>
            <label className="label">Ad Soyad *</label>
            <input className="input" value={fullName} onChange={(e) => setFullName(e.target.value)} />
          </div>
          <div>
            <label className="label">E-posta *</label>
            <input className="input" type="email" value={email} onChange={(e) => setEmail(e.target.value)} placeholder="ad.soyad@selcuk.edu.tr" />
          </div>
          <div>
            <label className="label">Personel numarası *</label>
            <input className="input" value={staffNo} onChange={(e) => setStaffNo(e.target.value)} />
          </div>
          {!user && (
            <div>
              <label className="label">Hesap türü</label>
              <select className="input" value={role} onChange={(e) => setRole(e.target.value as UserRole)}>
                {ROLES.map((r) => <option key={r} value={r}>{roleLabel[r]}</option>)}
              </select>
            </div>
          )}
        </div>
        {!user && <p className="text-sm text-stone-600">Kullanıcı için rastgele bir geçici şifre oluşturulur ve kayıttan sonra <b>bir kez</b> gösterilir.</p>}

        {showCourses && (
          <div>
            <div className="flex items-center justify-between">
              <label className="label">{role === "Assistant" ? "Yardımcı olduğu dersler" : "Sorumlu olduğu dersler"} ({courseIds.size})</label>
              <input className="input w-48 py-1 text-xs" placeholder="Ders ara…" value={courseFilter} onChange={(e) => setCourseFilter(e.target.value)} />
            </div>
            <div className="mt-1 max-h-56 overflow-y-auto rounded-lg border border-stone-200">
              {filtered.length === 0 && <p className="p-3 text-sm text-stone-500">Ders yok.</p>}
              {filtered.map((c) => (
                <label key={c.id} className="flex cursor-pointer items-center gap-3 border-b border-stone-100 px-3 py-2 text-sm last:border-0 hover:bg-stone-50">
                  <input type="checkbox" checked={courseIds.has(c.id)}
                    onChange={(e) => setCourseIds((s) => { const n = new Set(s); if (e.target.checked) n.add(c.id); else n.delete(c.id); return n; })} />
                  <span className="font-mono text-xs">{c.code}</span>
                  <span className="flex-1">{c.name}</span>
                  <span className="text-xs text-stone-500">{c.academicYear} {semesterLabel[c.semester]}</span>
                </label>
              ))}
            </div>
          </div>
        )}
        {tried && (missing.length > 0 || badEmail) && (
          <p className="text-sm text-red-700" role="alert">
            {missing.length > 0 ? `Doldurulması gereken alan: ${missing.join(", ")}.` : ""}{missing.length > 0 && badEmail ? " " : ""}{badEmail ? "E-posta adresi geçerli değil." : ""}
          </p>
        )}
        <ErrorText error={save.error} />
      </div>
    </Modal>
  );
}

function DeleteModal({ user, onClose, onDone }: { user: AdminUser | null; onClose: () => void; onDone: (msg: string) => void }) {
  const del = useMutation({
    mutationFn: () => api.del<{ deactivated: boolean }>(`/admin/users/${user!.id}`),
    onSuccess: (r) => {
      onDone(r.deactivated
        ? `${displayName(user)} sınav kaydı bulunan derslerin eğitmeni olduğu için silinmedi, pasifleştirildi (geçmiş dönem kayıtları korunur).`
        : `${displayName(user)} silindi.`);
      onClose();
    },
  });
  return (
    <Modal open={user !== null} title="Kullanıcıyı sil" onClose={onClose}
      footer={
        <>
          <button className="btn-outline" onClick={onClose}>Vazgeç</button>
          <button className="btn-danger" disabled={del.isPending} onClick={() => del.mutate()}>Sil</button>
        </>
      }>
      <p className="text-sm"><b>{displayName(user)}</b> ({user?.email}) silinsin mi?</p>
      <p className="mt-2 text-sm text-stone-500">Kullanıcının sınav verisi bulunan dersleri varsa hesap silinmez, pasifleştirilir.</p>
      <div className="mt-3"><ErrorText error={del.error} /></div>
    </Modal>
  );
}
