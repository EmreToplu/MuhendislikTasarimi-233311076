import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api/client";
import type { DeptOverview } from "../api/rolesTypes";
import { Spinner, ErrorText, PageHeader } from "../components/ui";
import { CoursesView } from "./DepartmentPage";
import UsersTab from "./admin/UsersTab";
import PasswordRequestsTab from "./admin/PasswordRequestsTab";
import BolognaTab from "./admin/BolognaTab";
import { useBolognaSyncStatus } from "../lib/bolognaSync";
import { semesterLabel } from "../lib/labels";
import DepartmentCatalogSection from "./admin/DepartmentCatalogSection";

type Tab = "dersler" | "hesaplar" | "sifre" | "bologna";
const TABS: { id: Tab; title: string }[] = [
  { id: "dersler", title: "Dersler ve atamalar" },
  { id: "hesaplar", title: "Öğretim elemanları ve yardımcılar" },
  { id: "sifre", title: "Şifre talepleri" },
  { id: "bologna", title: "Bologna'dan dersleri getir" },
];

/**
 * [ROLLER] Bölüm Yönetimi (/bolum-yonetimi): Bölüm Başkanlığının işleri. Bölümün derslerine öğretim elemanı ve yardımcı atama,
 * bölüm hesapları (öğretim elemanı ve Yardımcı Öğretim Elemanı), şifre sıfırlama talepleri ve Bologna'dan ders aktarımı.
 */
export default function BolumYonetimiPage() {
  const [tab, setTab] = useState<Tab>("dersler");
  const [year, setYear] = useState<string>("");
  const [semester, setSemester] = useState<string>("all");

  const overview = useQuery({
    queryKey: ["dept-overview", "head", year, semester],
    queryFn: () => api.get<DeptOverview>(`/department/overview?${new URLSearchParams({ ...(year ? { year } : {}), ...(semester !== "all" ? { semester } : {}) })}`),
  });
  const o = overview.data;
  const sync = useBolognaSyncStatus();
  const syncing = sync.data?.state === "Running";

  return (
    <div>
      <PageHeader
        title={o ? `Bölüm Yönetimi · ${o.department.name}` : "Bölüm Yönetimi"}
        subtitle={o ? o.facultyName : undefined}
        actions={o && tab === "dersler" && (
          <>
            <select className="input w-auto" value={o.year} onChange={(e) => setYear(e.target.value)} aria-label="Akademik yıl">
              <option value="all">Tüm yıllar</option>
              {o.years.map((y) => <option key={y} value={y}>{y} Akademik Yılı</option>)}
            </select>
            <select className="input w-auto" value={semester} onChange={(e) => setSemester(e.target.value)} aria-label="Dönem">
              <option value="all">Tüm dönemler</option>
              {(["Guz", "Bahar", "Yaz"] as const).map((x) => <option key={x} value={x}>{semesterLabel[x]}</option>)}
            </select>
          </>
        )}
      />

      <div className="mb-6 flex flex-wrap gap-1 rounded-xl bg-stone-200/60 p-1">
        {TABS.map((t) => (
          <button key={t.id} onClick={() => setTab(t.id)}
            className={`flex-1 rounded-lg px-4 py-2 text-sm font-medium transition ${tab === t.id ? "bg-white text-brand-dark shadow-sm" : "text-stone-600 hover:text-brand-dark"}`}>
            {t.title}
            {t.id === "bologna" && syncing && <span className="ml-2 text-xs font-normal text-orange-600">getiriliyor…</span>}
          </button>
        ))}
      </div>

      {tab === "dersler" && (overview.isLoading ? <Spinner /> : overview.error ? <ErrorText error={overview.error} /> : o && <CoursesView overview={o} allowAssign />)}
      {tab === "hesaplar" && <UsersTab />}
      {tab === "sifre" && <PasswordRequestsTab />}
      {tab === "bologna" && (
        <div className="space-y-10">
          <DepartmentCatalogSection />
          <div>
            <h2 className="mb-3">Ders öğrenme çıktıları (Bologna CSV karşılaştırması)</h2>
            <BolognaTab />
          </div>
        </div>
      )}
    </div>
  );
}
