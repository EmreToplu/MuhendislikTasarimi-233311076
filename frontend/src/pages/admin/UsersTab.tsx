import { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { AdminCourse, AdminUser, UserRole } from "../../api/types";
import type { Department } from "../../api/rolesTypes"; // [ROLLER]
import { TempPasswordModal } from "../../components/TempPasswordModal";
import { useAuth } from "../../auth/AuthContext";
import { Alert, ErrorText, Modal, Spinner } from "../../components/ui";
import { displayName, roleLabel, semesterLabel } from "../../lib/labels";
import { TITLES } from "../../components/CourseFormModal";

const ROLES: UserRole[] = ["Instructor", "DepartmentHead", "AdminInstructor", "Admin"]; // [ROLLER]
const roleBadge: Record<UserRole, string> = {
  Admin: "bg-brand-dark text-white",
  AdminInstructor: "bg-brand-gold text-brand-dark",
  Instructor: "bg-stone-200 text-stone-700",
  DepartmentHead: "bg-orange-100 text-orange-800",
};

/** Kullanıcı işlemleri: yeni kullanıcı, düzenleme (ders atama dahil), silme, yetkilendirme. */
export default function UsersTab() {
  const qc = useQueryClient();
  const { user: me, refreshUser } = useAuth();
  /** Admin herkesi yönetir; Admin + Öğretim Üyesi yalnızca öğretim üyelerini (sunucu listeyi buna göre süzer). */
  const fullAdmin = me?.role === "Admin";
  const isHead = me?.role === "DepartmentHead"; // [ROLLER] bölüm başkanı yalnızca kendi bölümündeki öğretim elemanlarını yönetir
  const users = useQuery({ queryKey: ["admin-users"], queryFn: () => api.get<AdminUser[]>("/admin/users") });
  const courses = useQuery({ queryKey: ["admin-courses"], queryFn: () => api.get<AdminCourse[]>("/admin/courses") });
  const departments = useQuery({ queryKey: ["org-departments"], queryFn: () => api.get<Department[]>("/organization/departments") });
  const deptName = (id?: number | null) => departments.data?.find((d) => d.id === id)?.name ?? "—";
  const [temp, setTemp] = useState<{ name: string; password: string } | null>(null); // [ROLLER] yalnızca bir kez gösterilir

  const [creating, setCreating] = useState(false);
  const [editing, setEditing] = useState<AdminUser | null>(null);
  const [deleting, setDeleting] = useState<AdminUser | null>(null);
  const [info, setInfo] = useState<string | null>(null);
  const [q, setQ] = useState("");

  const refresh = () => qc.invalidateQueries({ queryKey: ["admin-users"] });

  const setRole = useMutation({
    mutationFn: ({ id, role }: { id: number; role: UserRole }) => api.put(`/admin/users/${id}/role`, { role }),
    onSuccess: (_r, v) => {
      setInfo(`Yetki güncellendi: ${roleLabel[v.role]}`);
      refresh();
    },
  });
  const activate = useMutation({ mutationFn: (id: number) => api.post(`/admin/users/${id}/activate`), onSuccess: refresh });

  if (users.isLoading) return <Spinner />;
  const list = users.data!.filter((u) => !q || `${displayName(u)} ${u.email} ${u.staffNo}`.toLocaleLowerCase("tr").includes(q.toLocaleLowerCase("tr")));

  return (
    <div className="card p-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h2>Kullanıcı işlemleri</h2>
          <p className="mt-1 text-sm text-stone-600">
            {fullAdmin
              ? "Yeni kullanıcı ekleyin, bilgilerini, bölümünü ve derslerini düzenleyin, yetkisini değiştirin."
              : isHead
                ? "Kurumsal kimlik servisi yokken bölümünüzdeki öğretim elemanlarının hesaplarını ekleyin, düzenleyin ve derslerini atayın. Yeni hesabın geçici şifresi yalnızca bir kez gösterilir."
                : "Öğretim elemanlarını ekleyin, bilgilerini ve derslerini düzenleyin. Yönetici hesaplarını ve yetkileri yalnızca Admin yönetebilir."}
          </p>
        </div>
        <div className="flex gap-2">
          <input className="input w-56" placeholder="Ara…" value={q} onChange={(e) => setQ(e.target.value)} />
          <button className="btn-gold" onClick={() => setCreating(true)}>+ Yeni kullanıcı ekle</button>
        </div>
      </div>

      <div className="mt-4 space-y-2">
        {info && <Alert kind="success">{info}</Alert>}
        <ErrorText error={users.error || setRole.error || activate.error} />
      </div>

      <div className="mt-3 overflow-x-auto">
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
                  {u.mustChangePassword && u.isActive && <span className="badge ml-2 bg-amber-100 text-amber-800" title="İlk girişte şifre değiştirecek">Şifre bekliyor</span>}
                </td>
                <td>{u.email}</td>
                <td className="font-mono">{u.staffNo}</td>
                <td className="text-xs text-stone-600">{deptName(u.departmentId)}</td>
                <td>{u.role === "Admin" ? "—" : u.courseIds.length}</td>
                <td>
                  {u.id === me?.id || !fullAdmin ? (
                    <span className={`badge ${roleBadge[u.role]}`}>{roleLabel[u.role]}{u.id === me?.id && " (siz)"}</span>
                  ) : (
                    <select className={`rounded-full border-0 px-2 py-1 text-xs font-medium ${roleBadge[u.role]}`} value={u.role}
                      onChange={(e) => setRole.mutate({ id: u.id, role: e.target.value as UserRole })} aria-label="Yetki">
                      {ROLES.map((r) => <option key={r} value={r} className="bg-white text-stone-800">{roleLabel[r]}</option>)}
                    </select>
                  )}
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

      <UserFormModal open={creating} onClose={() => setCreating(false)} courses={courses.data ?? []} departments={departments.data ?? []}
        onSaved={(msg, t) => { setInfo(msg); if (t) setTemp(t); refresh(); }} />
      {editing && (
        <UserFormModal open user={editing} onClose={() => setEditing(null)} courses={courses.data ?? []} departments={departments.data ?? []}
          onSaved={(msg) => { setInfo(msg); refresh(); if (editing?.id === me?.id) void refreshUser(); }} />
      )}
      <TempPasswordModal open={temp !== null} name={temp?.name ?? ""} password={temp?.password ?? ""} onClose={() => setTemp(null)} />
      <DeleteModal user={deleting} onClose={() => setDeleting(null)} onDone={(msg) => { setInfo(msg); refresh(); }} />
    </div>
  );
}

function UserFormModal({ open, user, courses, departments, onClose, onSaved }: {
  open: boolean;
  user?: AdminUser;
  courses: AdminCourse[];
  departments: Department[];
  onClose: () => void;
  onSaved: (msg: string, temp?: { name: string; password: string }) => void;
}) {
  const { user: me } = useAuth();
  const [fullName, setFullName] = useState(user?.fullName ?? "");
  const [email, setEmail] = useState(user?.email ?? "");
  const [staffNo, setStaffNo] = useState(user?.staffNo ?? "");
  const [title, setTitle] = useState(user?.title ?? "");
  const [role, setRole] = useState<UserRole>(user?.role ?? "Instructor");
  const [departmentId, setDepartmentId] = useState<string>(user?.departmentId ? String(user.departmentId) : "");
  const dean = me?.role === "Admin" || me?.role === "AdminInstructor"; // bölüm seçimini dekanlık yapar (başkan: kendi bölümü)
  const [courseIds, setCourseIds] = useState<Set<number>>(new Set(user?.courseIds ?? []));
  const [courseFilter, setCourseFilter] = useState("");

  const save = useMutation({
    mutationFn: async () => {
      const body = { fullName, email, staffNo, role, title, departmentId: dean && departmentId ? Number(departmentId) : null };
      if (user) {
        await api.put(`/admin/users/${user.id}`, body);
        if (user.role !== "Admin") await api.put(`/admin/users/${user.id}/courses`, { courseIds: [...courseIds] });
        return `${displayName({ title, fullName })} güncellendi.`;
      }
      const res = await api.post<{ user: AdminUser; initialPassword: string }>("/admin/users", body);
      if (role !== "Admin" && courseIds.size > 0) await api.put(`/admin/users/${res.user.id}/courses`, { courseIds: [...courseIds] });
      return { msg: `${displayName({ title, fullName })} eklendi. Geçici şifre bir kez gösterilir; ilk girişte değiştirmesi istenecek.`,
        temp: { name: displayName({ title, fullName }), password: res.initialPassword } };
    },
    onSuccess: (res) => {
      if (typeof res === "string") onSaved(res);
      else onSaved(res.msg, res.temp);
      if (!user) {
        setFullName(""); setEmail(""); setStaffNo(""); setTitle(""); setRole("Instructor"); setCourseIds(new Set()); setDepartmentId("");
      }
      onClose();
    },
  });

  const showCourses = (user ? user.role : role) !== "Admin";
  const filtered = courses.filter((c) => !courseFilter || `${c.code} ${c.name}`.toLocaleLowerCase("tr").includes(courseFilter.toLocaleLowerCase("tr")));

  return (
    <Modal open={open} title={user ? "Kullanıcıyı düzenle" : "Yeni kullanıcı ekle"} onClose={onClose} wide
      footer={
        <>
          <button className="btn-outline" onClick={onClose}>Vazgeç</button>
          <button className="btn-primary" disabled={!fullName || !email || !staffNo || (!user && role === "DepartmentHead" && !departmentId) || save.isPending} onClick={() => save.mutate()}>Kaydet</button>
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
            <label className="label">Ad Soyad</label>
            <input className="input" value={fullName} onChange={(e) => setFullName(e.target.value)} />
          </div>
          <div>
            <label className="label">E-posta</label>
            <input className="input" type="email" value={email} onChange={(e) => setEmail(e.target.value)} placeholder="ad.soyad@selcuk.edu.tr" />
          </div>
          <div>
            <label className="label">Personel numarası</label>
            <input className="input" value={staffNo} onChange={(e) => setStaffNo(e.target.value)} />
          </div>
          {!user && me?.role === "Admin" && (
            <div>
              <label className="label">Yetki</label>
              <select className="input" value={role} onChange={(e) => setRole(e.target.value as UserRole)}>
                {ROLES.map((r) => <option key={r} value={r}>{roleLabel[r]}</option>)}
              </select>
            </div>
          )}
          {dean && (
            <div>
              <label className="label">Bölüm{role === "DepartmentHead" ? " (zorunlu)" : ""}</label>
              <select className="input" value={departmentId} onChange={(e) => setDepartmentId(e.target.value)}
                disabled={user?.role === "DepartmentHead"} title={user?.role === "DepartmentHead" ? "Bölüm başkanının bölümü, başkanlık devredilmeden değiştirilemez" : undefined}>
                <option value="">— Bölüm yok —</option>
                {departments.map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
              </select>
            </div>
          )}
        </div>
        {!user && <p className="text-sm text-stone-600">Kullanıcı için rastgele bir geçici şifre oluşturulur ve kayıttan sonra <b>bir kez</b> gösterilir.</p>}

        {showCourses && (
          <div>
            <div className="flex items-center justify-between">
              <label className="label">Sorumlu olduğu dersler ({courseIds.size})</label>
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
