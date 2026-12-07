import { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { CatalogCourse, Department, HeadCandidate, Organization } from "../../api/rolesTypes";
import { ErrorText, Modal, Spinner } from "../../components/ui";
import { errorText, useToast } from "../../components/feedback";

/** [ROLLER] Dekanlık: fakülte bilgisi, bölüm tanımı/düzenleme ve bölüm başkanı atama. */
export default function OrganizationTab() {
  const qc = useQueryClient();
  const toast = useToast();
  const org = useQuery({ queryKey: ["admin-org"], queryFn: () => api.get<Organization>("/admin/organization") });
  const [editing, setEditing] = useState<Department | "new" | null>(null);
  const [headFor, setHeadFor] = useState<Department | null>(null);
  const [facultyEdit, setFacultyEdit] = useState(false);

  const refresh = () => {
    qc.invalidateQueries({ queryKey: ["admin-org"] });
    qc.invalidateQueries({ queryKey: ["org-departments"] });
    qc.invalidateQueries({ queryKey: ["admin-users"] });
  };

  const [catalogFor, setCatalogFor] = useState<Department | null>(null);
  const sync = useMutation({
    mutationFn: (d: Department) => api.post(`/admin/departments/${d.id}/bologna-sync`, {}),
    onSuccess: () => { toast.success("Ders kataloğu Bologna'dan yenilendi."); refresh(); },
    onError: (e) => toast.error(errorText(e)),
  });

  const clearHead = useMutation({
    mutationFn: (d: Department) => api.put(`/admin/departments/${d.id}/head`, { userId: null }),
    onSuccess: () => { toast.success("Bölüm başkanı kaldırıldı."); refresh(); },
    onError: (e) => toast.error(errorText(e)),
  });

  if (org.isLoading) return <Spinner />;
  if (org.error) return <ErrorText error={org.error} />;
  const { faculty, departments } = org.data!;

  return (
    <div className="card p-6">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2>Fakülte ve bölümler</h2>
          <p className="mt-1 text-sm text-stone-600">
            Bölümleri tanımlayın, bölüm başkanı atayın. Bölüm başkanı atanan kullanıcının yetkisi <b>Bölüm Başkanı</b> olur;
            kendi bölümünün derslerini salt-okuma görür ve bölümündeki derslere öğretim elemanı atar.
          </p>
        </div>
        <button className="btn-gold" onClick={() => setEditing("new")}>+ Bölüm ekle</button>
      </div>

      <div className="mt-4 flex items-center justify-between rounded-xl border border-stone-200 bg-stone-50/60 px-4 py-3">
        <div>
          <div className="text-xs text-stone-500">Fakülte</div>
          <div className="font-semibold text-stone-900">{faculty.name} <span className="ml-1 font-mono text-xs text-stone-500">{faculty.code}</span></div>
        </div>
        <button className="btn-outline btn-sm" onClick={() => setFacultyEdit(true)}>Düzenle</button>
      </div>

      <div className="mt-4 overflow-x-auto">
        <table className="table">
          <thead>
            <tr>
              <th>Bölüm</th>
              <th>Kod</th>
              <th>Bölüm başkanı</th>
              <th>Ders</th>
              <th>Kullanıcı</th>
              <th>Bologna</th>
              <th className="text-right">İşlem</th>
            </tr>
          </thead>
          <tbody>
            {departments.map((d) => (
              <tr key={d.id}>
                <td className="font-medium">{d.name}</td>
                <td className="font-mono text-xs">{d.code}</td>
                <td>{d.headName ?? <span className="text-stone-400">Atanmadı</span>}</td>
                <td>{d.courseCount}</td>
                <td>{d.userCount}</td>
                <td>
                  {d.bolognaUrl ? (
                    <div className="flex flex-wrap items-center gap-2">
                      <button className="btn-outline btn-sm" onClick={() => setCatalogFor(d)}>Ders kataloğu</button>
                      <button className="btn-outline btn-sm" disabled={sync.isPending} onClick={() => sync.mutate(d)}>Yenile</button>
                    </div>
                  ) : <span className="text-stone-400">Adres yok</span>}
                </td>
                <td className="text-right">
                  <div className="flex justify-end gap-2">
                    <button className="btn-outline btn-sm" onClick={() => setHeadFor(d)}>{d.headUserId ? "Başkanı değiştir" : "Başkan ata"}</button>
                    {d.headUserId && <button className="btn-danger btn-sm" disabled={clearHead.isPending} onClick={() => clearHead.mutate(d)}>Başkanı kaldır</button>}
                    <button className="btn-outline btn-sm" onClick={() => setEditing(d)}>Düzenle</button>
                  </div>
                </td>
              </tr>
            ))}
            {departments.length === 0 && <tr><td colSpan={7} className="py-8 text-center text-stone-500">Henüz bölüm tanımlı değil.</td></tr>}
          </tbody>
        </table>
      </div>

      {editing && <DepartmentModal dept={editing === "new" ? undefined : editing} onClose={() => setEditing(null)} onSaved={() => { setEditing(null); refresh(); }} />}
      {catalogFor && <CatalogModal dept={catalogFor} onClose={() => setCatalogFor(null)} />}
      {headFor && <HeadModal dept={headFor} onClose={() => setHeadFor(null)} onSaved={() => { setHeadFor(null); refresh(); }} />}
      {facultyEdit && <FacultyModal name={faculty.name} code={faculty.code} onClose={() => setFacultyEdit(false)} onSaved={() => { setFacultyEdit(false); refresh(); }} />}
    </div>
  );
}

function DepartmentModal({ dept, onClose, onSaved }: { dept?: Department; onClose: () => void; onSaved: () => void }) {
  const toast = useToast();
  const [name, setName] = useState(dept?.name ?? "");
  const [code, setCode] = useState(dept?.code ?? "");
  const [url, setUrl] = useState("");
  const save = useMutation({
    mutationFn: () => (dept
      ? api.put(`/admin/departments/${dept.id}`, { name, code, bolognaUrl: url.trim() || null })
      : api.post("/admin/departments", { name, code: code || null, bolognaUrl: url.trim() })),
    onSuccess: () => { toast.success(dept ? "Bölüm güncellendi." : "Bölüm eklendi; ders kataloğu Bologna'dan çekildi."); onSaved(); },
  });
  const urlOk = url.trim().length > 0 || (dept !== undefined && !!dept.bolognaUrl);
  return (
    <Modal open title={dept ? "Bölümü düzenle" : "Yeni bölüm"} onClose={onClose}
      footer={<>
        <button className="btn-outline" onClick={onClose}>Vazgeç</button>
        <button className="btn-primary" disabled={!name.trim() || !urlOk || save.isPending} onClick={() => save.mutate()}>Kaydet</button>
      </>}>
      <div className="space-y-3">
        <div>
          <label className="label">Bologna ders sayfası adresi{dept ? "" : " *"}</label>
          <input className="input" value={url} onChange={(e) => setUrl(e.target.value)}
            placeholder={dept?.bolognaUrl ?? "https://bologna.selcuk.edu.tr/tr/Dersler/..."} />
          <p className="mt-1 text-xs text-stone-500">
            {dept ? (dept.bolognaUrl ? "Boş bırakırsanız mevcut adres ve katalog korunur; yeni adres girerseniz katalog yeniden çekilir." : "Bu bölüm için henüz adres yok; adres girerseniz katalog çekilir.")
              : "Bölümün Bologna \"Dersler\" sayfasının adresi. Dersin kodu, adı, AKTS ve dönemi bu sayfadan otomatik alınır."}
          </p>
        </div>
        <div>
          <label className="label">Bölüm adı</label>
          <input className="input" value={name} onChange={(e) => setName(e.target.value)} placeholder="Bilgisayar Mühendisliği" autoFocus />
        </div>
        <div>
          <label className="label">Kod</label>
          <input className="input uppercase" value={code} onChange={(e) => setCode(e.target.value)} placeholder={dept ? "" : "Boş bırakılırsa addan üretilir"} />
        </div>
        {dept && <p className="text-xs text-stone-500">Adı değiştirirseniz bölümdeki derslerin bölüm adı da güncellenir.</p>}
        <ErrorText error={save.error} />
      </div>
    </Modal>
  );
}

function CatalogModal({ dept, onClose }: { dept: Department; onClose: () => void }) {
  const cat = useQuery({ queryKey: ["dept-catalog", dept.id], queryFn: () => api.get<CatalogCourse[]>(`/departments/${dept.id}/catalog`) });
  const rows = cat.data ?? [];
  const semesters = Array.from(new Set(rows.map((r) => r.curriculumSemester))).sort((a, b) => a - b);
  return (
    <Modal open title={`${dept.name} · ders kataloğu`} onClose={onClose}
      footer={<button className="btn-outline" onClick={onClose}>Kapat</button>}>
      {cat.isLoading ? <Spinner /> : cat.error ? <ErrorText error={cat.error} /> : (
        <div className="space-y-4">
          <p className="text-xs text-stone-500">{rows.length} ders · kaynak: {dept.bolognaUrl}</p>
          {semesters.map((s) => (
            <div key={s}>
              <div className="mb-1 text-sm font-semibold text-stone-700">{s}. dönem</div>
              <table className="table">
                <thead><tr><th>Kod</th><th>Ders adı</th><th>AKTS</th><th>Tür</th><th>Koordinatör</th></tr></thead>
                <tbody>
                  {rows.filter((r) => r.curriculumSemester === s).map((r) => (
                    <tr key={r.code}>
                      <td className="font-mono text-xs">{r.code}</td>
                      <td>{r.name}</td>
                      <td>{r.ects}</td>
                      <td>{r.courseType}</td>
                      <td className="text-xs">{r.coordinator}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ))}
          {rows.length === 0 && <p className="py-6 text-center text-stone-500">Katalog boş. Bologna adresini kontrol edip yenileyin.</p>}
        </div>
      )}
    </Modal>
  );
}

function FacultyModal({ name: n0, code: c0, onClose, onSaved }: { name: string; code: string; onClose: () => void; onSaved: () => void }) {
  const toast = useToast();
  const [name, setName] = useState(n0);
  const [code, setCode] = useState(c0);
  const save = useMutation({
    mutationFn: () => api.put("/admin/organization/faculty", { name, code }),
    onSuccess: () => { toast.success("Fakülte bilgisi güncellendi."); onSaved(); },
  });
  return (
    <Modal open title="Fakülteyi düzenle" onClose={onClose}
      footer={<>
        <button className="btn-outline" onClick={onClose}>Vazgeç</button>
        <button className="btn-primary" disabled={!name.trim() || save.isPending} onClick={() => save.mutate()}>Kaydet</button>
      </>}>
      <div className="space-y-3">
        <div><label className="label">Fakülte adı</label><input className="input" value={name} onChange={(e) => setName(e.target.value)} /></div>
        <div><label className="label">Kod</label><input className="input uppercase" value={code} onChange={(e) => setCode(e.target.value)} /></div>
        <ErrorText error={save.error} />
      </div>
    </Modal>
  );
}

function HeadModal({ dept, onClose, onSaved }: { dept: Department; onClose: () => void; onSaved: () => void }) {
  const toast = useToast();
  const [q, setQ] = useState("");
  const [sel, setSel] = useState<number | null>(dept.headUserId);
  const cands = useQuery({ queryKey: ["admin-head-candidates"], queryFn: () => api.get<HeadCandidate[]>("/admin/head-candidates") });
  const save = useMutation({
    mutationFn: () => api.put(`/admin/departments/${dept.id}/head`, { userId: sel }),
    onSuccess: () => { toast.success("Bölüm başkanı atandı."); onSaved(); },
  });
  const list = (cands.data ?? []).filter((c) => !q || `${c.displayName} ${c.email}`.toLocaleLowerCase("tr").includes(q.toLocaleLowerCase("tr")));
  return (
    <Modal open title={`${dept.name} · Bölüm başkanı`} onClose={onClose}
      footer={<>
        <button className="btn-outline" onClick={onClose}>Vazgeç</button>
        <button className="btn-primary" disabled={sel === null || sel === dept.headUserId || save.isPending} onClick={() => save.mutate()}>Başkan olarak ata</button>
      </>}>
      <div className="space-y-3">
        <p className="text-sm text-stone-600">
          Seçilen kullanıcının rolü <b>Bölüm Başkanı</b> olur ve bu bölüme bağlanır. Önceki başkan öğretim elemanı rolüne döner.
        </p>
        <input className="input" placeholder="Ad ya da e-posta ara…" value={q} onChange={(e) => setQ(e.target.value)} autoFocus />
        <div className="max-h-64 overflow-y-auto rounded-lg border border-stone-200">
          {cands.isLoading && <p className="p-3 text-sm text-stone-500">Yükleniyor…</p>}
          {list.map((c) => (
            <label key={c.userId} className="flex cursor-pointer items-center gap-3 border-b border-stone-100 px-3 py-2 text-sm last:border-0 hover:bg-stone-50">
              <input type="radio" name="head" checked={sel === c.userId} onChange={() => setSel(c.userId)} />
              <span className="flex-1">{c.displayName}<span className="ml-2 text-xs text-stone-500">{c.email}</span></span>
              {c.role === "DepartmentHead" && <span className="badge bg-orange-100 text-orange-800">Başkan</span>}
            </label>
          ))}
          {!cands.isLoading && list.length === 0 && <p className="p-3 text-sm text-stone-500">Uygun kullanıcı yok.</p>}
        </div>
        <ErrorText error={save.error} />
      </div>
    </Modal>
  );
}
