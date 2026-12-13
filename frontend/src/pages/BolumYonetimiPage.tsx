import { useEffect, useState } from "react";
import { usePageTour } from "../components/Tour";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api/client";
import type { DeptOverview } from "../api/rolesTypes";
import { Spinner, ErrorText, PageHeader } from "../components/ui";
import DepartmentPage, { CoursesView } from "./DepartmentPage";
import UsersTab from "./admin/UsersTab";
import PasswordRequestsTab from "./admin/PasswordRequestsTab";
import DepartmentCatalogSection from "./admin/DepartmentCatalogSection";
import { useBolognaSyncStatus } from "../lib/bolognaSync";
import { semesterLabel } from "../lib/labels";
import { SideNav, useSideNavSelection, type SideNavGroup } from "../components/SideNav";
import AuditTab from "./admin/AuditTab"; // [KAYIT]
import NewDeptCourseModal from "./admin/NewDeptCourseModal";
import { HeadReportCenter } from "../components/ReportCenter"; // [RAPOR]
import type { Semester } from "../api/types";

const IDS = ["dersler", "hesaplar", "raporlar", "kayitlar", "sifre", "bologna"];
const TITLES: Record<string, string> = {
  dersler: "Dersler",
  hesaplar: "Öğretim Elemanları",
  raporlar: "Raporlar",
  kayitlar: "İşlem kayıtları",
  sifre: "Şifre talepleri",
  bologna: "Dersleri Güncelle",
};

/**
 * [ROLLER] Bölüm Yönetimi (/bolum-yonetimi): Bölüm Başkanının işleri, sol menüde. Derslere öğretim elemanı ve asistan atama,
 * bölüm hesapları, bölüm raporları, şifre sıfırlama talepleri ve Bologna'dan ders aktarımı.
 */
export default function BolumYonetimiPage() {
  const [sel, select] = useSideNavSelection("sd_bolum_section", IDS);
  usePageTour(`bolum.${sel}`);
  // Dönem süzgeci: "" = içinde bulunulan dönem (sunucu seçer), "all" = tümü, "2026-2027|Guz" = o dönem
  const [term, setTerm] = useState<string>("");
  const [year, semester] = term === "all" ? ["all", ""] : term ? term.split("|") : ["", ""];
  // Kapalı dersler (açılmamış katalog dersleri, kapatılmış/arşivlenmiş dönem dersleri) başta gizli
  const [showClosed, setShowClosed] = useState(false);
  const [newOpen, setNewOpen] = useState(false);

  const overview = useQuery({
    queryKey: ["dept-overview", "head", term],
    queryFn: () => api.get<DeptOverview>(`/department/overview?${new URLSearchParams({ ...(year ? { year } : {}), ...(semester ? { semester } : {}) })}`),
    placeholderData: (prev) => prev,   // dönem değişirken liste (ve sıralama) yerinde kalır
    // Dekanlık bir dönemi açıp kapatınca dönem seçici güncellensin: sayfaya/sekmeye dönüldüğünde yeniden okunur
    refetchOnMount: "always",
    refetchOnWindowFocus: true,
  });
  const o = overview.data;
  // Seçili dönem dekanlıkça kapatıldıysa (artık seçeneklerde yoksa) içinde bulunulan döneme dön
  useEffect(() => {
    if (!o || term === "" || term === "all" || !o.terms) return;
    if (!o.terms.some((t) => `${t.year}|${t.semester}` === term)) setTerm("");
  }, [o, term]);
  // İlk açılışta içinde bulunulan dönemi seç (sunucunun verdiği seçeneklerden)
  useEffect(() => {
    if (!o || term !== "" || !o.terms?.length) return;
    const cur = o.terms.find((t) => t.isCurrent) ?? o.terms[0];
    setTerm(`${cur.year}|${cur.semester}`);
  }, [o, term]);
  const sync = useBolognaSyncStatus();
  const syncing = sync.data?.state === "Running";

  const groups: SideNavGroup[] = [
    { title: "Bölüm", items: [
      { id: "dersler", title: TITLES.dersler, icon: "books" },
      { id: "hesaplar", title: TITLES.hesaplar, icon: "users" },
      { id: "raporlar", title: TITLES.raporlar, icon: "chart" },
    ] },
    { title: "Diğer", items: [
      { id: "kayitlar", title: TITLES.kayitlar, icon: "list", tour: "menu-kayitlar" },
      { id: "sifre", title: TITLES.sifre, icon: "key" },
      { id: "bologna", title: TITLES.bologna, icon: "download",
        badge: syncing ? <span className={`h-2 w-2 shrink-0 animate-pulse rounded-full ${sel === "bologna" ? "bg-white" : "bg-orange-500"}`} title="Dersler güncelleniyor" /> : undefined },
    ] },
  ];

  return (
    <div>
      <SideNav groups={groups} active={sel} onSelect={select} />
      <PageHeader
        title={o ? `${TITLES[sel]}` : TITLES[sel]}
        subtitle={o ? `${o.department.name} · ${o.facultyName}${sel === "bologna" && syncing ? " · dersler güncelleniyor…" : ""}` : undefined}
        actions={o && sel === "dersler" && (
          <>
          <select className="input w-auto" value={term || "all"} onChange={(e) => setTerm(e.target.value)} aria-label="Dönem">
            <option value="all">Tümü</option>
            {(o.terms ?? []).map((t) => (
              <option key={`${t.year}|${t.semester}`} value={`${t.year}|${t.semester}`}>
                {t.year} {semesterLabel[t.semester]}{t.courseCount ? ` (${t.courseCount} ders)` : ""}
              </option>
            ))}
          </select>
          <button aria-pressed={showClosed} onClick={() => setShowClosed((v) => !v)}
            className={showClosed ? "btn-primary" : "btn bg-stone-200 text-stone-700 hover:bg-stone-300"}>
            Kapalı dersler
          </button>
          <button className="btn-gold" onClick={() => setNewOpen(true)}>+ Yeni ders</button>
          </>
        )}
      />

      {sel === "dersler" && (overview.isLoading || term === "" ? <Spinner /> : overview.error ? <ErrorText error={overview.error} /> : o && <CoursesView overview={o} allowAssign showClosed={showClosed} allTerms={term === "all"} />)}
      {newOpen && o && (
        <NewDeptCourseModal overview={o} year={year && year !== "all" ? year : null}
          semester={semester ? (semester as Semester) : null} onClose={() => setNewOpen(false)} />
      )}
      {sel === "hesaplar" && <UsersTab />}
      {sel === "raporlar" && <HeadReportCenter comparison={<DepartmentPage embedded />} />}
      {sel === "kayitlar" && <AuditTab scope="head" />}
      {sel === "sifre" && <PasswordRequestsTab />}
      {sel === "bologna" && <DepartmentCatalogSection />}
    </div>
  );
}
