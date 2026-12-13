// [ROLLER] Bölüm Yönetimi: bölüm başkanı Bologna'dan dersleri ve ders öğrenim çıktılarını getirir, kaynak adresini değiştirir,
// katalog derslerini (çıktılarıyla) düzenler. Liste veritabanından okunur.
import { useEffect, useRef, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { BolognaSyncStatus, CatalogCourse, CatalogOutcome, DepartmentCatalog } from "../../api/rolesTypes";
import { BOLOGNA_SYNC_KEY, useBolognaSyncStatus } from "../../lib/bolognaSync";
import { Alert, ErrorText, Modal, Spinner } from "../../components/ui";
import { errorText, useConfirm, useToast } from "../../components/feedback";
import { CatalogInfo, CatalogTables } from "../../components/CatalogTables";

const KEY = ["dept-catalog", "head"];

export default function DepartmentCatalogSection() {
  const qc = useQueryClient();
  const toast = useToast();
  const confirm = useConfirm();
  const q = useQuery({ queryKey: KEY, queryFn: () => api.get<DepartmentCatalog>("/department/catalog"), staleTime: 0, refetchOnMount: "always" });
  const status = useBolognaSyncStatus();
  const [url, setUrl] = useState("");
  const [editingUrl, setEditingUrl] = useState(false);
  const [editing, setEditing] = useState<CatalogCourse | null>(null);
  const c = q.data;
  const st = status.data;
  const running = st?.state === "Running";
  useEffect(() => { if (c && !editingUrl) setUrl(c.bolognaUrl ?? ""); }, [c, editingUrl]);

  // İş sürerken başka sekmeye geçilip dönülse de durum sunucudan okunur; biten iş bir kez bildirilir ve liste tazelenir.
  const seen = useRef<string | null>(null);
  const listed = useRef<string | null>(null);
  useEffect(() => {
    if (!st) return;
    // 1. aşama bitti: ders listesi yazıldı, katalog hemen tazelenir; öğrenim çıktıları arkada gelir.
    if (st.state === "Running" && st.phase === "outcomes" && listed.current !== st.startedAt) {
      listed.current = st.startedAt;
      qc.invalidateQueries({ queryKey: ["dept-catalog"] });
      qc.invalidateQueries({ queryKey: ["dept-overview"] });
    }
    if (st.state === "Running") { if (seen.current === null) seen.current = ""; return; }   // sürerken görüldü: bitince bildir
    if (st.state === "Idle" || !st.finishedAt) return;
    const id = `${st.startedAt}|${st.finishedAt}`;
    if (seen.current === null) { seen.current = id; return; }   // sayfa açılırken eski sonuç için bildirim gösterme
    if (seen.current === id) return;
    seen.current = id;
    qc.invalidateQueries({ queryKey: ["dept-catalog"] });
    qc.invalidateQueries({ queryKey: ["dept-overview"] });
    if (st.state === "Succeeded" && st.result && st.kind === "retry") {
      const left = st.result.outcomeFailures.length;
      if (st.result.added > 0) toast.success(`${st.result.added} dersin öğrenim çıktıları getirildi.${left ? ` ${left} ders hâlâ okunamadı.` : ""}`);
      else toast.error("Öğrenim çıktıları yine okunamadı. Bologna sitesi yanıt vermiyor olabilir; biraz sonra yeniden deneyin.");
    } else if (st.state === "Succeeded" && st.result) {
      setEditingUrl(false);
      const outs = st.result.catalog.courses.reduce((n, x) => n + x.outcomes.length, 0);
      toast.success(`Bologna'dan ${st.result.added} ders ve ${outs} öğrenim çıktısı getirildi.`);
      // Sistemde kayıtlı olup Bologna'da bulunamayan aktif dersler: pasife alınsın mı, aktif mi kalsın?
      const missing = st.result.missing ?? [];
      if (missing.length > 0) askMissing(st.result.catalog.courses.filter((x) => missing.includes(x.code) && x.isActive));
    } else if (st.state === "Failed") toast.error(st.error ?? "Bologna'dan dersler getirilemedi.");
  }, [st, qc, toast]);

  // Aktif/pasif (tek ders ya da Bologna'da bulunamayanlar topluca)
  const setActive = useMutation({
    mutationFn: (v: { ids: number[]; isActive: boolean }) => api.put<DepartmentCatalog>("/department/catalog/active", v),
    onSuccess: (r, v) => {
      qc.setQueryData(KEY, r);
      qc.invalidateQueries({ queryKey: ["dept-overview"] });
      toast.success(v.ids.length === 1
        ? `${r.courses.find((x) => x.id === v.ids[0])?.code ?? "Ders"} ${v.isActive ? "aktif yapıldı" : "pasife alındı"}.`
        : `${v.ids.length} ders ${v.isActive ? "aktif yapıldı" : "pasife alındı"}.`);
    },
    onError: (e) => toast.error(errorText(e)),
  });
  async function askMissing(list: CatalogCourse[]) {
    if (list.length === 0) return;
    const names = list.slice(0, 15).map((x) => `${x.code} ${x.name}`).join(", ") + (list.length > 15 ? ` ve ${list.length - 15} ders daha` : "");
    const close = await confirm({
      title: `${list.length} ders Bologna'da bulunamadı`,
      message: `Sistemde kayıtlı olan şu dersler Bologna'daki ders listesinde yok: ${names}. Bu dersler silinmedi. Pasife alınsın mı, yoksa aktif mi kalsın? Pasif ders Dersler sayfasında görünmez ve yeni dönemlerde açılamaz; daha önce girilmiş sınavları değişmez.`,
      confirmText: "Pasife al",
      cancelText: "Aktif kalsın",
    });
    if (close) setActive.mutate({ ids: list.map((x) => x.id), isActive: false });
  }
  const missingOpen = (c?.courses ?? []).filter((x) => x.missingFromBologna && x.isActive);

  const started = (r: BolognaSyncStatus) => {
    if (seen.current === null) seen.current = "";
    qc.setQueryData(BOLOGNA_SYNC_KEY, r);
  };
  const sync = useMutation({
    mutationFn: (overwrite: boolean) => api.post<BolognaSyncStatus>(`/department/bologna-sync?overwriteEdited=${overwrite}`, {}),
    onSuccess: started,
    onError: (e) => toast.error(errorText(e)),
  });
  const saveUrl = useMutation({
    mutationFn: () => api.put<BolognaSyncStatus>("/department/bologna-url", { url: url.trim() }),
    onSuccess: started,
    onError: (e) => toast.error(errorText(e)),
  });
  const retry = useMutation({
    mutationFn: (codes: string[]) => api.post<BolognaSyncStatus>("/department/bologna-sync/retry-outcomes", { codes }),
    onSuccess: started,
    onError: (e) => toast.error(errorText(e)),
  });
  const busy = running || sync.isPending || saveUrl.isPending || retry.isPending;

  const overwrite = async () => {
    const ok = await confirm({
      title: "Düzenlenen dersler de yenilensin mi?",
      message: "Elle düzenlediğiniz derslerin bilgileri ve öğrenim çıktıları Bologna'daki hâliyle değiştirilecek. Bu işlem geri alınamaz.",
      confirmText: "Bologna'dan yenile",
      tone: "danger",
    });
    if (ok) sync.mutate(true);
  };

  const last = st?.state === "Succeeded" ? st.result : null;
  const pct = st && st.total > 0 ? Math.round((st.done / st.total) * 100) : 0;
  return (
    <section className="space-y-4">
      <div data-tour="bologna-adres" className="card space-y-4 p-5">
        <div className="flex items-start justify-between gap-3">
          <div>
            <h2>Bölüm ders kataloğu</h2>
            {c ? <CatalogInfo catalog={c} /> : <p className="text-xs text-stone-500">Dersler ve öğrenim çıktıları bölümün Bologna "Dersler" sayfasından alınır.</p>}
          </div>
          <button className="btn-primary ml-auto shrink-0" disabled={busy || !c?.bolognaUrl} onClick={() => sync.mutate(false)}>
            {running ? (st?.phase === "outcomes" ? "Çıktılar çekiliyor…" : "Dersler güncelleniyor…") : "Dersleri Güncelle"}
          </button>
        </div>
        <div>
          <label className="label">Kaynak adresi (Bologna "Dersler" sayfası)</label>
          <div className="flex flex-wrap gap-2">
            <input className="input min-w-0 flex-1" value={url} disabled={busy}
              placeholder="https://bologna.selcuk.edu.tr/tr/Dersler/…"
              onChange={(e) => { setUrl(e.target.value); setEditingUrl(true); }} />
            {editingUrl && !running && (
              <>
                <button className="btn-outline" disabled={busy} onClick={() => { setEditingUrl(false); setUrl(c?.bolognaUrl ?? ""); }}>Vazgeç</button>
                <button className="btn-gold" disabled={busy || !url.trim() || url.trim() === c?.bolognaUrl} onClick={() => saveUrl.mutate()}>Kaydet ve getir</button>
              </>
            )}
          </div>
          <p className="mt-1 text-xs text-stone-500">Adres değişince dersler yeni adresten getirilir; sayfa okunamazsa adres değişmez.</p>
        </div>
        {running && (
          <div className="rounded-lg border border-orange-200 bg-orange-50 px-4 py-3 text-sm text-orange-800">
            <div className="flex justify-between gap-3">
              <span>{st!.kind === "retry"
                ? `Öğrenim çıktıları yeniden getiriliyor: ${st!.done} / ${st!.total} ders.`
                : st!.phase === "outcomes"
                  ? `Ders listesi güncellendi. Öğrenim çıktıları çekiliyor: ${st!.done} / ${st!.total} ders.`
                  : "Bologna'daki ders listesi okunuyor…"}</span>
              {st!.total > 0 && <span className="font-medium">%{pct}</span>}
            </div>
            <div className="mt-2 h-1.5 overflow-hidden rounded-full bg-orange-100"><div className="h-full bg-orange-500 transition-all" style={{ width: `${pct}%` }} /></div>
            <p className="mt-2 text-xs">
              {st!.phase === "outcomes"
                ? "Dersleri şimdiden açabilir ve atayabilirsiniz; çıktılar geldikçe kataloğa yazılır. Bologna sitesi ders başına 1-2 saniyede yanıt verdiği için bu kısım birkaç dakika sürebilir."
                : "İşlem sunucuda sürüyor; başka sekmeye ya da sayfaya geçebilirsiniz, döndüğünüzde durum burada görünür."}
            </p>
          </div>
        )}
        {st?.state === "Failed" && (
          <Alert kind="error">
            <b>Dersler güncellenemedi.</b> {st.error} Katalogdaki mevcut dersler değişmedi.
            {st.finishedAt && <span className="block text-xs opacity-80">{new Date(st.finishedAt).toLocaleString("tr-TR")}</span>}
          </Alert>
        )}
        {last && last.keptEdited > 0 && (
          <Alert kind="info">
            Elle düzenlediğiniz {last.keptEdited} ders korundu.{" "}
            <button className="underline" disabled={busy} onClick={overwrite}>Bunları da Bologna'dan yenile</button>
          </Alert>
        )}
        {!running && missingOpen.length > 0 && (
          <Alert kind="warning">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <span>{missingOpen.length} aktif ders son aktarımda Bologna'da bulunamadı: {missingOpen.slice(0, 10).map((x) => x.code).join(", ")}{missingOpen.length > 10 ? " …" : ""}.</span>
              <button className="btn-outline btn-sm shrink-0 bg-white" disabled={setActive.isPending} onClick={() => askMissing(missingOpen)}>Karar ver</button>
            </div>
          </Alert>
        )}
        {last && last.outcomeFailures.length > 0 && (
          <Alert kind="warning">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <span>
                {last.outcomeFailures.length} dersin öğrenim çıktıları okunamadı: {last.outcomeFailures.slice(0, 12).join(", ")}{last.outcomeFailures.length > 12 ? " …" : ""}.
              </span>
              <button className="btn-outline btn-sm shrink-0 bg-white" disabled={busy} onClick={() => retry.mutate(last.outcomeFailures)}>
                {retry.isPending ? "Başlatılıyor…" : "Tekrar dene"}
              </button>
            </div>
          </Alert>
        )}
      </div>
      {q.isLoading ? <Spinner /> : q.error ? <ErrorText error={q.error} /> : c && (
        <>
          {!c.bolognaUrl && <Alert kind="info">Bu bölüm için Bologna adresi kayıtlı değil. Yukarıya bölümün Bologna "Dersler" sayfasının adresini girin.</Alert>}
          <div data-tour="bologna-katalog"><CatalogTables catalog={c} onEdit={setEditing} emptyText={'Katalog boş. "Dersleri Güncelle" düğmesine basın.'}
            onToggleActive={(x, on) => setActive.mutate({ ids: [x.id], isActive: on })} busyId={setActive.isPending ? setActive.variables?.ids[0] ?? null : null} /></div>
        </>
      )}
      {editing && <CatalogCourseModal course={editing} onClose={() => setEditing(null)} onSaved={() => { setEditing(null); qc.invalidateQueries({ queryKey: ["dept-catalog"] }); }} />}
    </section>
  );
}

type OutRow = CatalogOutcome & { key: number };

/** Katalog dersini (bilgiler + öğrenim çıktıları) düzenleme penceresi. */
function CatalogCourseModal({ course, onClose, onSaved }: { course: CatalogCourse; onClose: () => void; onSaved: () => void }) {
  const toast = useToast();
  const [code, setCode] = useState(course.code);
  const [name, setName] = useState(course.name);
  const [semester, setSemester] = useState(String(course.curriculumSemester));
  const [ects, setEcts] = useState(String(course.ects).replace(".", ","));
  const [type, setType] = useState(course.courseType === "Seçmeli" ? "Seçmeli" : "Zorunlu");
  const [coordinator, setCoordinator] = useState(course.coordinator);
  const [rows, setRows] = useState<OutRow[]>(course.outcomes.map((o, i) => ({ ...o, key: i })));
  const [nextKey, setNextKey] = useState(course.outcomes.length);

  const setRow = (key: number, patch: Partial<CatalogOutcome>) => setRows((p) => p.map((r) => (r.key === key ? { ...r, ...patch } : r)));
  const addRow = () => {
    const n = rows.length + 1;
    const prefix = rows[0]?.code.match(/^(.*?)(\d+)$/)?.[1] ?? "D.Ö.Ç.";
    setRows((p) => [...p, { key: nextKey, code: `${prefix}${n}`, description: "", contribution: "" }]);
    setNextKey((k) => k + 1);
  };
  const move = (i: number, d: number) => setRows((p) => {
    const j = i + d;
    if (j < 0 || j >= p.length) return p;
    const n = [...p]; [n[i], n[j]] = [n[j], n[i]]; return n;
  });

  const ectsNum = Number(ects.replace(",", "."));
  const semNum = Number(semester);
  const valid = code.trim() && name.trim() && Number.isFinite(ectsNum) && semNum >= 1 && semNum <= 12
    && rows.every((r) => (r.code.trim() && r.description.trim()) || (!r.code.trim() && !r.description.trim()));

  const save = useMutation({
    mutationFn: () => api.put<CatalogCourse>(`/department/catalog/courses/${course.id}`, {
      code: code.trim(), name: name.trim(), curriculumSemester: semNum, ects: ectsNum, courseType: type, coordinator: coordinator.trim(),
      outcomes: rows.map((r) => ({ code: r.code.trim(), description: r.description.trim(), contribution: r.contribution.trim() })),
    }),
    onSuccess: () => { toast.success(`${code.trim()} dersi kaydedildi.`); onSaved(); },
  });

  return (
    <Modal open wide title={`${course.code} · ${course.name}`} onClose={onClose}
      footer={<>
        <button className="btn-outline" onClick={onClose}>Vazgeç</button>
        <button className="btn-primary" disabled={!valid || save.isPending} onClick={() => save.mutate()}>Kaydet</button>
      </>}>
      <div className="space-y-5">
        <div className="grid gap-3 sm:grid-cols-6">
          <div className="sm:col-span-2"><label className="label">Ders kodu</label><input className="input font-mono" value={code} onChange={(e) => setCode(e.target.value)} /></div>
          <div className="sm:col-span-4"><label className="label">Ders adı</label><input className="input" value={name} onChange={(e) => setName(e.target.value)} /></div>
          <div className="sm:col-span-1"><label className="label">Dönem</label><input className="input" type="number" min={1} max={12} value={semester} onChange={(e) => setSemester(e.target.value)} /></div>
          <div className="sm:col-span-1"><label className="label">AKTS</label><input className="input" inputMode="decimal" value={ects} onChange={(e) => setEcts(e.target.value)} /></div>
          <div className="sm:col-span-2">
            <label className="label">Tür</label>
            <select className="input" value={type} onChange={(e) => setType(e.target.value)}><option>Zorunlu</option><option>Seçmeli</option></select>
          </div>
          <div className="sm:col-span-2"><label className="label">Koordinatör</label><input className="input" value={coordinator} onChange={(e) => setCoordinator(e.target.value)} /></div>
        </div>

        <div>
          <div className="mb-2 flex items-center justify-between">
            <div className="text-sm font-semibold text-stone-700">Ders öğrenim çıktıları ({rows.length})</div>
            <button className="btn-outline btn-sm" onClick={addRow}>+ Çıktı ekle</button>
          </div>
          {rows.length === 0 && <p className="py-3 text-center text-sm text-stone-500">Çıktı yok. "Çıktı ekle" ile ekleyin.</p>}
          <div className="space-y-2">
            {rows.map((r, i) => (
              <div key={r.key} className="flex flex-wrap items-start gap-2 sm:flex-nowrap">
                <input className="input w-28 font-mono text-xs" value={r.code} placeholder="D.Ö.Ç.1" aria-label="Çıktı kodu" onChange={(e) => setRow(r.key, { code: e.target.value })} />
                <textarea className="input flex-1 resize-y" rows={Math.max(2, Math.ceil(r.description.length / 70))} value={r.description} placeholder="Çıktı açıklaması" aria-label="Çıktı açıklaması"
                  onChange={(e) => setRow(r.key, { description: e.target.value })} />
                <input className="input w-28 text-xs" value={r.contribution} placeholder="Katkı" aria-label="Katkı" onChange={(e) => setRow(r.key, { contribution: e.target.value })} />
                <div className="flex shrink-0 gap-1">
                  <button className="btn-outline btn-sm" disabled={i === 0} onClick={() => move(i, -1)} aria-label="Yukarı taşı">↑</button>
                  <button className="btn-outline btn-sm" disabled={i === rows.length - 1} onClick={() => move(i, 1)} aria-label="Aşağı taşı">↓</button>
                  <button className="btn-danger btn-sm" onClick={() => setRows((p) => p.filter((x) => x.key !== r.key))} aria-label="Çıktıyı sil">Sil</button>
                </div>
              </div>
            ))}
          </div>
          <p className="mt-2 text-xs text-stone-500">Kaydedilen ders "Düzenlendi" olarak işaretlenir ve Bologna'dan yeniden getirirken korunur. Ders sayfasındaki "Bologna'dan getir" çıktıları bu listeden alır.</p>
        </div>
        <ErrorText error={save.error} />
      </div>
    </Modal>
  );
}
