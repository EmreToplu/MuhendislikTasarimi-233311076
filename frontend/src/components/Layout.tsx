import { Link, NavLink, Outlet, useLocation } from "react-router-dom";
import ErrorBoundary from "./ErrorBoundary";
import ProfileMenu from "./ProfileMenu";
import { useAuth } from "../auth/AuthContext";
import { isDeanRole, isDeptHead } from "../lib/labels"; // [ROLLER]
import { Logo } from "./ui";
import { Icon, useSideNavHost } from "./SideNav";
import { TourButton, TourProvider } from "./Tour";
import SystemBanner from "./SystemBanner"; // [YONETIM]

export default function Layout() {
  const { user } = useAuth();
  const location = useLocation();
  const nav = useSideNavHost();   // sol menüyü kullanan sayfa (Bölüm Yönetimi, Dekanlık Yönetimi) varsa panel ve düğme

  // [ROLLER] Menü: dekan → Dekanlık Yönetimi; bölüm başkanı → Bölüm Yönetimi; herkes → Ders Panosu (+ Bölüm Raporları)
  const head = isDeptHead(user?.role);

  const navCls = ({ isActive }: { isActive: boolean }) =>
    `rounded-lg px-3 py-1.5 text-sm font-medium transition ${
      isActive ? "bg-orange-50 text-orange-700" : "text-stone-600 hover:bg-stone-100 hover:text-stone-900"
    }`;


  return (
    <nav.Provider value={nav.ctx}>
    <TourProvider>
    <div className="flex min-h-screen flex-col">
      <header className="no-print sticky top-0 z-40 border-b border-stone-200/80 bg-white/90 backdrop-blur">
        <div className="flex h-16 items-center gap-6 px-4 lg:px-6">
          {/* Logo her sayfada aynı yerde dursun: menü düğmesi olmayan sayfalarda aynı genişlikte boşluk */}
          {!nav.active && <span className="-mr-3 h-9 w-9 shrink-0" aria-hidden="true" />}
          {nav.active && (
            <button onClick={() => nav.setOpen(!nav.open)} aria-expanded={nav.open}
              title={nav.open ? "Menüyü kapat" : "Menüyü aç"} aria-label={nav.open ? "Menüyü kapat" : "Menüyü aç"}
              className={`-mr-3 rounded-lg p-2 transition ${nav.open ? "bg-orange-50 text-orange-700" : "text-stone-500 hover:bg-stone-100 hover:text-stone-900"}`}>
              <Icon name="menu" />
            </button>
          )}
          <Link to="/" className="flex items-center gap-3">
            <Logo size={36} />
            <span className="leading-tight">
              <span className="block text-sm font-semibold text-stone-900">Sınav Değerlendirme</span>
              <span className="block text-xs text-stone-500">Selçuk Üniversitesi</span>
            </span>
          </Link>

          <nav className="flex gap-1">
            {isDeanRole(user?.role) && <NavLink to="/dekanlik" className={navCls}>Dekanlık Yönetimi</NavLink>}
            {head && <NavLink to="/bolum-yonetimi" className={navCls}>Bölüm Yönetimi</NavLink>}
            <NavLink to="/panel" className={navCls}>Ders Panosu</NavLink>
            {/* [KAYIT] Dekan ve başkanın kayıtları kendi yönetim sayfasında; öğretim elemanı ve yardımcı için ayrı sayfa */}
            {!isDeanRole(user?.role) && !head && <NavLink to="/islem-kayitlari" data-tour="nav-islem" className={navCls}>İşlem Kayıtları</NavLink>}
          </nav>

          <div className="ml-auto flex items-center gap-3">
            <TourButton />
            <ProfileMenu />
          </div>
        </div>
      </header>
      <SystemBanner />

      <div className="flex flex-1">
        <aside data-tour="menu" ref={nav.setSlot} aria-hidden={!nav.active || !nav.open}
          className={`no-print sticky top-16 h-[calc(100vh-4rem)] shrink-0 overflow-y-auto overflow-x-hidden border-r border-stone-200/80 bg-white transition-[width] duration-200 ${
            nav.active && nav.open ? "w-64" : "w-0 border-r-0"
          }`} />
        <main className="mx-auto w-full min-w-0 max-w-7xl flex-1 px-4 py-8">
          <ErrorBoundary resetKey={location.pathname}><Outlet /></ErrorBoundary>
        </main>
      </div>

      <footer className="no-print py-6 text-center text-xs text-stone-400">
        © {new Date().getFullYear()} Selçuk Üniversitesi · Sınav Değerlendirme Sistemi
      </footer>
    </div>
    </TourProvider>
    </nav.Provider>
  );
}
