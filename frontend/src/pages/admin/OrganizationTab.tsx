import { useEffect, useRef, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { Department, DepartmentCatalog, HeadCandidate, Organization } from "../../api/rolesTypes";
import { CatalogInfo, CatalogTables } from "../../components/CatalogTables";
import { ErrorText, Modal, Spinner } from "../../components/ui";
import { errorText, useConfirm, useToast } from "../../components/feedback";

/** [ROLLER] Dekanlık: fakülte bilgisi, bölüm tanımı/düzenleme ve bölüm başkanı atama. */
export default function OrganizationTab() {
  const qc = useQueryClient();
  const toast = useToast();
  // Bologna aktarımı süren bölüm varsa liste 2 sn'de bir tazelenir; aktarım sunucuda sürdüğü için pencere ya da site kapansa da biter.
  const org = useQuery({
    queryKey: ["admin-org"],
    queryFn: () => api.get<Organization>("/admin/organization"),
    refetchInterval: (q) => (q.state.data?.departments.some((d) => d.syncState === "Running") ? 2000 : false),
  });
  const [editing, setEditing] = useState<Department | "new" | null>(null);
  const [headFor, setHeadFor] = useState<Department | null>(null);
  const [facultyEdit, setFacultyEdit] = useState(false);

  const refresh = () => {
    qc.invalidateQueries({ queryKey: ["admin-org"] });
    qc.invalidateQueries({ queryKey: ["org-departments"] });
    qc.invalidateQueries({ queryKey: ["admin-users"] });
  };

  const [catalogFor, setCatalogFor] = useState<Department | null>(null);

  // Bu sayfada sürerken görülen aktarım bitince bir kez bildirilir.
  const running = useRef<Set<number>>(new Set());
  const listed = useRef<Set<number>>(new Set());
  useEffect(() => {
    const list = org.data?.departments;
    if (!list) return;
    for (const d of list) {
      // Ders listesi yazılınca katalog hemen görünür; çıktılar arkada gelmeye devam eder.
      if (d.syncState === "Running" && d.syncPhase === "outcomes" && !listed.current.has(d.id)) {
        listed.current.add(d.id);
        qc.invalidateQueries({ queryKey: ["dept-catalog"] });
      }
      if (d.syncState === "Running") { running.current.add(d.id); continue; }
      listed.current.delete(d.id);
      if (!running.current.has(d.id)) continue;
      running.current.delete(d.id);
      if (d.syncState === "Failed") toast.error(`${d.name}: dersler Bologna'dan çekilemedi. ${d.syncError ?? ""}`);
      else toast.success(`${d.name} bölümünün dersleri ve öğrenim çıktıları çekildi.`);
      qc.invalidateQueries({ queryKey: ["dept-catalog"] });
    }
  }, [org.data, qc, toast]);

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
        <button data-tour="bolum-ekle" className="btn-gold" onClick={() => setEditing("new")}>+ Bölüm ekle</button>
      </div>

      <div data-tour="fakulte" className="mt-4 flex items-center justify-between rounded-xl border border-stone-200 bg-stone-50/60 px-4 py-3">
        <div>
          <div className="text-xs text-stone-500">Fakülte</div>
          <div className="font-semibold text-stone-900">{faculty.name} <span className="ml-1 font-mono text-xs text-stone-500">{faculty.code}</span></div>
        </div>
        <button className="btn-outline btn-sm" onClick={() => setFacultyEdit(true)}>Düzenle</button>
      </div>

      <div data-tour="bolum-tablo" className="mt-4 overflow-x-auto">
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
              <tr key={d.id} className={d.isActive === false ? "bg-stone-50/70 text-stone-500" : undefined}>
                <td className="font-medium">
                  {d.name}
                  {d.isActive === false && <span className="badge ml-2 bg-stone-200 text-stone-600">Pasif</span>}
                  {d.syncState === "Running" && (
                    <div className="mt-1 flex items-center gap-2 text-xs font-normal text-orange-700" role="status">
                      <span className="h-3 w-3 shrink-0 animate-spin rounded-full border-2 border-orange-200 border-t-orange-500" />
                      {d.syncPhase === "outcomes"
                        ? `Dersler eklendi; öğrenim çıktıları çekiliyor ${d.syncDone} / ${d.syncTotal}`
                        : "Ders listesi çekiliyor…"}
                    </div>
                  )}
                  {d.syncState === "Failed" && (
                    <div className="mt-1 max-w-md text-xs font-normal text-red-700">Dersler çekilemedi: {d.syncError} Adresi düzenleyip yeniden deneyebilirsiniz.</div>
                  )}
                </td>
                <td className="font-mono text-xs">{d.code}</td>
                <td>{d.headName ?? <span className="text-stone-400">Atanmadı</span>}</td>
                <td>{d.courseCount}</td>
                <td>{d.userCount}</td>
                <td data-tour="bolum-islem">
                  <button className="btn-outline btn-sm" onClick={() => setCatalogFor(d)}>Ders kataloğu</button>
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
  const confirm = useConfirm();
  const [active, setActive] = useState(dept?.isActive ?? true);
  const [name, setName] = useState(dept?.name ?? "");
  const [code, setCode] = useState(dept?.code ?? "");
  const [url, setUrl] = useState("");
  const save = useMutation({
    mutationFn: () => (dept
      ? api.put(`/admin/departments/${dept.id}`, { name, code, bolognaUrl: url.trim() || null, isActive: active })
      : api.post("/admin/departments", { name, code: code || null, bolognaUrl: url.trim() })),
    onSuccess: () => { toast.success(dept ? "Bölüm güncellendi." : "Bölüm eklendi."); onSaved(); },
  });
  const remove = useMutation({
    mutationFn: () => api.del(`/admin/departments/${dept!.id}`),
    onSuccess: () => { toast.success(`${dept!.name} bölümü silindi.`); onSaved(); },
    onError: (e) => toast.error(errorText(e)),
  });
  const syncing = dept?.syncState === "Running";
  const linked = dept ? [dept.courseCount > 0 && `${dept.courseCount} ders`, dept.userCount > 0 && `${dept.userCount} kullanıcı`].filter(Boolean).join(", ") : "";
  const askDelete = async () => {
    const ok = await confirm({
      title: `${dept!.name} silinsin mi?`,
      message: "Bölüm, ders kataloğu ve dönem kayıtlarıyla birlikte kalıcı olarak silinecek. Bu işlem geri alınamaz.",
      confirmText: "Bölümü sil",
      tone: "danger",
    });
    if (ok) remove.mutate();
  };
  const urlOk = url.trim().length > 0 || (dept !== undefined && !!dept.bolognaUrl);
  return (
    <Modal open title={dept ? "Bölümü düzenle" : "Yeni bölüm"} onClose={onClose}
      footer={<>
        <button className="btn-outline" onClick={onClose}>Vazgeç</button>
        <button className="btn-primary" disabled={!name.trim() || !urlOk || save.isPending} onClick={() => save.mutate()}>{save.isPending ? "Kaydediliyor…" : "Kaydet"}</button>
      </>}>
      <div className="space-y-3">
        <div>
          <label className="label">Bologna ders sayfası adresi{dept ? "" : " *"}</label>
          <input className="input" value={url} disabled={syncing} onChange={(e) => setUrl(e.target.value)}
            placeholder={dept?.bolognaUrl ?? "https://bologna.selcuk.edu.tr/tr/Dersler/..."} />
          <p className="mt-1 text-xs text-stone-500">
            {syncing ? "Dersler şu anda çekiliyor; adresi aktarım bitince değiştirebilirsiniz." : dept ? (dept.bolognaUrl ? "Boş bırakırsanız mevcut adres ve katalog korunur; yeni adres girerseniz katalog yeniden çekilir." : "Bu bölüm için henüz adres yok; adres girerseniz katalog çekilir.")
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
        {dept && (
          <div className="space-y-3 border-t border-stone-200 pt-4">
            <div className="flex items-center justify-between gap-3">
              <div>
                <div className="text-sm font-semibold text-stone-800">Bölüm durumu</div>
                <p className="text-xs text-stone-500">Pasif bölümde yeni ders açılamaz; mevcut dersler, raporlar ve kullanıcılar korunur.</p>
              </div>
              <div className="inline-flex shrink-0 rounded-lg border border-stone-200 bg-stone-50 p-0.5">
                {[true, false].map((v) => (
                  <button key={String(v)} type="button" onClick={() => setActive(v)} disabled={save.isPending}
                    className={`rounded-md px-3 py-1.5 text-sm font-medium ${active === v ? "bg-brand-gold text-white shadow-sm" : "text-stone-600"}`}>
                    {v ? "Aktif" : "Pasif"}
                  </button>
                ))}
              </div>
            </div>
            <div className="flex items-center justify-between gap-3 rounded-lg border border-red-200 px-3 py-2.5">
              <div>
                <div className="text-sm font-semibold text-red-700">Bölümü sil</div>
                <p className="text-xs text-stone-500">
                  {linked ? `Bu bölüme bağlı ${linked} var; silinemez. Bölümü pasife alabilirsiniz.` : "Bölüme bağlı ders ya da kullanıcı yok; kalıcı olarak silinebilir."}
                </p>
              </div>
              <button type="button" className="btn-danger btn-sm shrink-0" disabled={!!linked || syncing || remove.isPending || save.isPending} onClick={askDelete}>
                {remove.isPending ? "Siliniyor…" : "Sil"}
              </button>
            </div>
          </div>
        )}
        <ErrorText error={save.error} />
      </div>
    </Modal>
  );
}

/** Dekanlık: bölümün ders kataloğu. Her açılışta veritabanından yeniden okunur. */
function CatalogModal({ dept, onClose }: { dept: Department; onClose: () => void }) {
  const cat = useQuery({
    queryKey: ["dept-catalog", dept.id],
    queryFn: () => api.get<DepartmentCatalog>(`/departments/${dept.id}/catalog`),
    staleTime: 0,
    gcTime: 0,
    refetchOnMount: "always",
  });
  return (
    <Modal open wide title={`${dept.name} · ders kataloğu`} onClose={onClose}
      footer={<button className="btn-outline" onClick={onClose}>Kapat</button>}>
      {cat.isLoading ? <Spinner /> : cat.error ? <ErrorText error={cat.error} /> : cat.data && (
        <div className="space-y-4">
          <CatalogInfo catalog={cat.data} showSource />
          <CatalogTables catalog={cat.data}
            emptyText={cat.data.bolognaUrl ? "Katalog boş. Bölüm başkanı Bölüm Yönetimi > Dersleri Güncelle'den dersleri getirdiğinde burada listelenir." : "Bu bölüm için Bologna adresi kayıtlı değil. Bölümü düzenleyip adresi girin."} />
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
