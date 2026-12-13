// [ROLLER] Bölüm ders kataloğu tablosu (dekanlık "Ders kataloğu" penceresi ve Bölüm Yönetimi "Dersleri Güncelle" bölümü).
// Ders adına tıklayınca dersin Bologna öğrenim çıktıları açılır; onEdit verilirse satırda "Düzenle" düğmesi çıkar.
import { Fragment, useState } from "react";
import type { CatalogCourse, DepartmentCatalog } from "../api/rolesTypes";

/** Ders ve çıktı sayısı; altında son aktarım zamanı. showSource: kaynak adresi başka yerde yazmıyorsa (dekanlık penceresi). */
export function CatalogInfo({ catalog, showSource = false }: { catalog: DepartmentCatalog; showSource?: boolean }) {
  const outcomes = catalog.courses.reduce((n, c) => n + c.outcomes.length, 0);
  return (
    <div className="space-y-0.5 text-xs text-stone-500">
      <p>{catalog.courses.length} ders · {outcomes} öğrenim çıktısı</p>
      {catalog.syncedAt && <p>Bologna'dan son aktarım: {new Date(catalog.syncedAt).toLocaleString("tr-TR")}</p>}
      {showSource && catalog.bolognaUrl && <p className="break-all">Kaynak: <a className="underline" href={catalog.bolognaUrl} target="_blank" rel="noreferrer">{catalog.bolognaUrl}</a></p>}
    </div>
  );
}

/**
 * Dersleri müfredat dönemine göre gruplar. Satıra tıklayınca dersin öğrenim çıktıları açılır (birden fazla ders açık kalabilir);
 * açık dersin satırı turuncu olur, kapatınca eski haline döner.
 */
export function CatalogTables({ catalog, emptyText, onEdit, onToggleActive, busyId }: {
  catalog: DepartmentCatalog; emptyText: string; onEdit?: (c: CatalogCourse) => void;
  /** Verilirse satırda "Aktif / Pasif" düğmesi çıkar (bölüm başkanı). */
  onToggleActive?: (c: CatalogCourse, active: boolean) => void; busyId?: number | null;
}) {
  const [open, setOpen] = useState<Set<number>>(new Set());
  const toggle = (id: number) => setOpen((p) => { const n = new Set(p); if (n.has(id)) n.delete(id); else n.add(id); return n; });
  const rows = catalog.courses;
  const semesters = Array.from(new Set(rows.map((r) => r.curriculumSemester))).sort((a, b) => a - b);
  if (rows.length === 0) return <p className="py-6 text-center text-stone-500">{emptyText}</p>;
  const cols = (onEdit ? 7 : 6) + (onToggleActive ? 1 : 0);
  return (
    <div className="space-y-8">
      {semesters.map((s) => {
        const list = rows.filter((r) => r.curriculumSemester === s);
        return (
          <section key={s}>
            <div className="mb-2 flex items-baseline gap-3 border-l-4 border-orange-500 pl-3">
              <h3 className="text-lg font-semibold text-stone-900">{s}. dönem</h3>
              <span className="text-sm text-stone-500">{list.length} ders</span>
            </div>
            <div className="card overflow-x-auto p-0">
              {/* Tüm dönem tablolarında sütunlar aynı hizada: sabit düzen + aynı sütun genişlikleri */}
              <table className="table table-fixed">
                <colgroup>
                  <col className="w-[9%]" />
                  <col className={onEdit ? (onToggleActive ? "w-[25%]" : "w-[33%]") : "w-[43%]"} />
                  <col className="w-[6%]" />
                  <col className="w-[9%]" />
                  <col className="w-[27%]" />
                  <col className="w-[6%]" />
                  {onToggleActive && <col className="w-[8%]" />}
                  {onEdit && <col className="w-[10%]" />}
                </colgroup>
                <thead><tr><th>Kod</th><th>Ders adı</th><th>AKTS</th><th>Tür</th><th>Koordinatör</th><th>Çıktı</th>{onToggleActive && <th>Durum</th>}{onEdit && <th />}</tr></thead>
                <tbody>
                  {list.map((r) => {
                    const on = open.has(r.id);
                    return (
                      <Fragment key={r.id}>
                        <tr onClick={() => toggle(r.id)} aria-expanded={on} title={on ? "Çıktıları gizle" : "Öğrenim çıktılarını göster"}
                          className={`cursor-pointer transition ${on ? "bg-orange-500 text-white hover:bg-orange-500 [&>td]:text-white" : r.isActive === false ? "bg-stone-50 text-stone-500 hover:bg-orange-50" : "hover:bg-orange-50"}`}>
                          <td className="font-mono text-xs">{r.code}</td>
                          <td>
                            {r.name}
                            {r.isEdited && <span className={`badge ml-2 ${on ? "bg-white/20 text-white" : "bg-amber-50 text-amber-700"}`} title="Bölüm başkanı elle düzenledi; yeniden aktarımda korunur">Düzenlendi</span>}
                            {r.isActive === false && !onToggleActive && <span className={`badge ml-2 ${on ? "bg-white/20 text-white" : "bg-stone-200 text-stone-600"}`} title="Ders pasif: Dersler sayfasında görünmez, dönem için açılamaz">Pasif</span>}
                            {r.missingFromBologna && <span className={`badge ml-2 ${on ? "bg-white/20 text-white" : "bg-red-50 text-red-700"}`} title="Son aktarımda Bologna'da bulunamadı">Bologna'da yok</span>}
                          </td>
                          <td>{r.ects}</td>
                          <td>{r.courseType}</td>
                          <td className="truncate text-xs" title={r.coordinator}>{r.coordinator}</td>
                          <td>{r.outcomes.length > 0 ? r.outcomes.length : <span className={`text-xs ${on ? "text-white" : "text-stone-400"}`}>yok</span>}</td>
                          {onToggleActive && (
                            <td onClick={(e) => e.stopPropagation()}>
                              <button role="switch" aria-checked={r.isActive !== false} disabled={busyId === r.id}
                                aria-label={`${r.code} dersi ${r.isActive !== false ? "aktif; pasife almak için tıklayın" : "pasif; aktif yapmak için tıklayın"}`}
                                title={r.isActive !== false ? "Ders aktif. Pasife almak için tıklayın." : "Ders pasif: Dersler sayfasında görünmez. Aktif yapmak için tıklayın."}
                                onClick={() => onToggleActive(r, r.isActive === false)}
                                className={`badge cursor-pointer whitespace-nowrap ${r.isActive !== false ? "bg-emerald-100 text-emerald-800 hover:bg-emerald-200" : "bg-stone-200 text-stone-600 hover:bg-stone-300"}`}>
                                {r.isActive !== false ? "Aktif" : "Pasif"}
                              </button>
                            </td>
                          )}
                          {onEdit && <td className="text-right"><button className="btn-outline btn-sm" onClick={(e) => { e.stopPropagation(); onEdit(r); }}>Düzenle</button></td>}
                        </tr>
                        {on && (
                          <tr>
                            <td colSpan={cols} className="bg-orange-50/60">
                              {r.outcomes.length === 0 ? <span className="text-xs text-stone-500">Bu ders için öğrenim çıktısı yok.</span> : (
                                <ul className="space-y-1 py-1 text-sm">
                                  {r.outcomes.map((o) => (
                                    <li key={o.code} className="flex gap-3">
                                      <span className="w-20 shrink-0 font-mono text-xs text-orange-700">{o.code}</span>
                                      <span className="flex-1">{o.description}</span>
                                      {o.contribution && <span className="shrink-0 text-xs text-stone-500">{o.contribution}</span>}
                                    </li>
                                  ))}
                                </ul>
                              )}
                            </td>
                          </tr>
                        )}
                      </Fragment>
                    );
                  })}
                </tbody>
              </table>
            </div>
          </section>
        );
      })}
    </div>
  );
}
