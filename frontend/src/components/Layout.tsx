import { Link, NavLink, Outlet } from "react-router-dom";
import { useAuth } from "../auth/AuthContext";
import { canSeeDepartments, displayName, isDeanRole, isDeptHead, roleLabel } from "../lib/labels"; // [ROLLER]
import { Logo } from "./ui";

export default function Layout() {
  const { user, logout } = useAuth();

  // [ROLLER] Menü: dekan → Dekanlık Yönetimi; bölüm başkanı → Bölüm Yönetimi; herkes → Ders Panosu (+ Bölüm Raporları)
  const head = isDeptHead(user?.role);

  const navCls = ({ isActive }: { isActive: boolean }) =>
    `rounded-lg px-3 py-1.5 text-sm font-medium transition ${
      isActive ? "bg-orange-50 text-orange-700" : "text-stone-600 hover:bg-stone-100 hover:text-stone-900"
    }`;

  const initials = (user?.fullName ?? "")
    .split(" ")
    .filter(Boolean)
    .slice(0, 2)
    .map((w) => w[0])
    .join("")
    .toLocaleUpperCase("tr");

  return (
    <div className="flex min-h-screen flex-col">
      <header className="no-print sticky top-0 z-40 border-b border-stone-200/80 bg-white/90 backdrop-blur">
        <div className="mx-auto flex h-16 max-w-7xl items-center gap-6 px-4">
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
            {canSeeDepartments(user?.role) && <NavLink to="/bolum-raporlari" className={navCls}>Bölüm Raporları</NavLink>}
            <NavLink to="/panel" className={navCls}>Ders Panosu</NavLink>
          </nav>

          <div className="ml-auto flex items-center gap-3">
            <div className="hidden text-right leading-tight sm:block">
              <div className="text-sm font-medium text-stone-900">{displayName(user)}</div>
              <div className="text-xs text-stone-500">{user && roleLabel[user.role]}</div>
            </div>
            <span className="flex h-9 w-9 items-center justify-center rounded-full bg-orange-100 text-xs font-semibold text-orange-700">
              {initials}
            </span>
            <button onClick={logout} title="Çıkış yap" aria-label="Çıkış yap"
              className="rounded-lg p-2 text-stone-500 transition hover:bg-stone-100 hover:text-stone-900">
              <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round" className="h-5 w-5">
                <path d="M15 4h3a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-3M10 17l5-5-5-5M15 12H4" />
              </svg>
            </button>
          </div>
        </div>
      </header>

      <main className="mx-auto w-full max-w-7xl flex-1 px-4 py-8">
        <Outlet />
      </main>

      <footer className="no-print py-6 text-center text-xs text-stone-400">
        © {new Date().getFullYear()} Selçuk Üniversitesi · Sınav Değerlendirme Sistemi
      </footer>
    </div>
  );
}
