// [ROLLER] Bölüm Yönetimi: bölüm başkanı dekanlığın kaydettiği Bologna adresinden dersleri getirir; liste veritabanından okunur.
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { DepartmentCatalog } from "../../api/rolesTypes";
import { Alert, ErrorText, Spinner } from "../../components/ui";
import { errorText, useToast } from "../../components/feedback";
import { CatalogInfo, CatalogTables } from "../../components/CatalogTables";

export default function DepartmentCatalogSection() {
  const qc = useQueryClient();
  const toast = useToast();
  const q = useQuery({
    queryKey: ["dept-catalog", "head"],
    queryFn: () => api.get<DepartmentCatalog>("/department/catalog"),
    staleTime: 0,
    refetchOnMount: "always",
  });
  const sync = useMutation({
    mutationFn: () => api.post<DepartmentCatalog>("/department/bologna-sync", {}),
    onSuccess: (r) => {
      qc.setQueryData(["dept-catalog", "head"], r);
      qc.invalidateQueries({ queryKey: ["dept-catalog"] });
      toast.success(`Bologna'dan ${r.courses.length} ders getirildi.`);
    },
    onError: (e) => toast.error(errorText(e)),
  });

  const c = q.data;
  return (
    <section className="space-y-4">
      <div className="card flex flex-wrap items-start justify-between gap-3 p-5">
        <div>
          <h2>Bölüm ders kataloğu</h2>
          {c ? <CatalogInfo catalog={c} /> : <p className="text-xs text-stone-500">Ders kodları ve adları bölümün Bologna "Dersler" sayfasından alınır.</p>}
        </div>
        <button className="btn-primary" disabled={sync.isPending || !c?.bolognaUrl} onClick={() => sync.mutate()}>
          {sync.isPending ? "Getiriliyor…" : "Bologna'dan dersleri getir"}
        </button>
      </div>
      {q.isLoading ? <Spinner /> : q.error ? <ErrorText error={q.error} /> : c && (
        <>
          {!c.bolognaUrl && <Alert kind="info">Bu bölüm için Bologna adresi kayıtlı değil. Dekanlıktan bölüm kaydına adresi eklemesini isteyin.</Alert>}
          <CatalogTables catalog={c} emptyText={'Katalog boş. "Bologna\'dan dersleri getir" düğmesine basın.'} />
        </>
      )}
    </section>
  );
}
