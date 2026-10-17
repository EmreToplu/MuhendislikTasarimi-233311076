import { Link, NavLink, Outlet } from "react-router-dom";
import { useAuth } from "../auth/AuthContext";
import { hasCourses, isAdminRole, roleLabel } from "../lib/labels";
import { Logo } from "./ui";

export default function Layout() {
  const { user, logout } = useAuth();

  const navCls = ({ isActive }: { isActive: boolean }) =>
    `rounded-md px-3 py-1.5 text-sm font-medium transition ${
      isActive ? "bg-brand-gold text-brand-dark" : "text-stone-200 hover:bg-white/10"
    }`;

  return (
    <div className="flex min-h-screen flex-col">
      <header className="no-print bg-brand-dark text-white">
        <div className="mx-auto flex max-w-7xl flex-wrap items-center gap-4 px-4 py-3">
          <Link to="/" className="flex items-center gap-3">
            <span className="rounded-full bg-white p-0.5">
              <Logo size={40} />
            </span>
            <span className="leading-tight">
              <span className="block text-sm font-semibold">Sınav Değerlendirme Sistemi</span>
              <span className="block text-xs text-brand-gold">Selçuk Üniversitesi</span>
            </span>
          </Link>

          <nav className="ml-2 flex gap-1">
            {hasCourses(user?.role) && (
              <NavLink to="/panel" className={navCls}>
                Ders Panosu
              </NavLink>
            )}
            {isAdminRole(user?.role) && (
              <NavLink to="/yonetim" className={navCls}>
                Yönetim Paneli
              </NavLink>
            )}
          </nav>

          <div className="ml-auto flex items-center gap-3 text-sm">
            <div className="text-right leading-tight">
              <div className="font-medium">{user?.fullName}</div>
              <div className="text-xs text-stone-400">{user && roleLabel[user.role]}</div>
            </div>
            <button onClick={logout} className="rounded-md border border-white/20 px-3 py-1.5 text-xs hover:bg-white/10">
              Çıkış
            </button>
          </div>
        </div>
        <div className="h-1 bg-brand-gold" />
      </header>

      <main className="mx-auto w-full max-w-7xl flex-1 px-4 py-8">
        <Outlet />
      </main>

      <footer className="no-print border-t border-stone-200 py-4 text-center text-xs text-stone-500">
        © {new Date().getFullYear()} Selçuk Üniversitesi · Sınav Değerlendirme Sistemi
      </footer>
    </div>
  );
}
