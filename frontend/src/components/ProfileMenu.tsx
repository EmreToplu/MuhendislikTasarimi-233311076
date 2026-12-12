// [ROLLER] Sağ üstteki profil kartı (tasarım A): ad, e-posta, rol ve bölüm; Hesap bilgilerim (e-posta), Şifre değiştir, Çıkış.
import { useSystemStatus } from "./SystemBanner"; // [YONETIM]
import { useEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { useAuth } from "../auth/AuthContext";
import { displayName, roleLabel } from "../lib/labels";
import { ErrorText, Modal } from "./ui";
import { useToast } from "./feedback";

export default function ProfileMenu() {
  const { user, logout } = useAuth();
  const [open, setOpen] = useState(false);
  const [dialog, setDialog] = useState<"email" | "password" | null>(null);
  const box = useRef<HTMLDivElement>(null);

  // Kartın dışına tıklayınca ya da Esc ile kapanır
  useEffect(() => {
    if (!open) return;
    const onDown = (e: MouseEvent) => { if (box.current && !box.current.contains(e.target as Node)) setOpen(false); };
    const onKey = (e: KeyboardEvent) => { if (e.key === "Escape") setOpen(false); };
    document.addEventListener("mousedown", onDown);
    document.addEventListener("keydown", onKey);
    return () => { document.removeEventListener("mousedown", onDown); document.removeEventListener("keydown", onKey); };
  }, [open]);

  if (!user) return null;
  const initials = (user.fullName ?? "").split(" ").filter(Boolean).slice(0, 2).map((w) => w[0]).join("").toLocaleUpperCase("tr");
  const pick = (d: "email" | "password") => { setOpen(false); setDialog(d); };
  const Item = ({ icon, children, onClick, danger }: { icon: string; children: string; onClick: () => void; danger?: boolean }) => (
    <button onClick={onClick} className={`flex w-full items-center gap-3 px-4 py-2 text-left text-sm transition hover:bg-stone-50 ${danger ? "text-red-600" : "text-stone-700"}`}>
      <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth={1.7} strokeLinecap="round" strokeLinejoin="round"
        className={`h-[18px] w-[18px] ${danger ? "" : "text-stone-400"}`} aria-hidden="true"><path d={icon} /></svg>
      {children}
    </button>
  );

  return (
    <div className="relative" ref={box}>
      <button onClick={() => setOpen((v) => !v)} aria-haspopup="menu" aria-expanded={open}
        className={`flex items-center gap-3 rounded-xl py-1 pl-3 pr-1 transition hover:bg-stone-100 ${open ? "bg-stone-100" : ""}`}>
        <span className="hidden text-right leading-tight sm:block">
          <span className="block text-sm font-medium text-stone-900">{displayName(user)}</span>
          <span className="block text-xs text-stone-500">{roleLabel[user.role]}</span>
        </span>
        <span className="flex h-9 w-9 items-center justify-center rounded-full bg-orange-100 text-xs font-semibold text-orange-700">{initials}</span>
      </button>

      {open && (
        <div role="menu" className="absolute right-0 top-full z-50 mt-2 w-80 overflow-hidden rounded-xl border border-stone-200 bg-white shadow-lg">
          <div className="flex items-center gap-3 border-b border-stone-100 px-4 py-3">
            <span className="flex h-11 w-11 shrink-0 items-center justify-center rounded-full bg-orange-100 text-sm font-semibold text-orange-700">{initials}</span>
            <div className="min-w-0 leading-snug">
              <div className="truncate text-sm font-medium text-stone-900">{displayName(user)}</div>
              <div className="truncate text-xs text-stone-500">{user.email}</div>
              <div className="truncate text-xs text-stone-500">{roleLabel[user.role]}{user.departmentName ? ` · ${user.departmentName}` : ""}</div>
            </div>
          </div>
          <div className="py-1">
            <Item icon="M12 7a4 4 0 1 0 0 .01M6 21v-2a4 4 0 0 1 4-4h4a4 4 0 0 1 4 4v2" onClick={() => pick("email")}>Hesap bilgilerim</Item>
            <Item icon="M5 13a2 2 0 0 1 2-2h10a2 2 0 0 1 2 2v6a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2zM8 11V7a4 4 0 1 1 8 0v4" onClick={() => pick("password")}>Şifre değiştir</Item>
          </div>
          <div className="border-t border-stone-100 py-1">
            <Item icon="M15 4h3a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-3M10 17l5-5-5-5M15 12H4" onClick={logout} danger>Çıkış yap</Item>
          </div>
        </div>
      )}
      {/* Üst çubuk (backdrop-blur) içindeki sabit konumlu pencereler kesilmesin diye sayfa gövdesine çizilir */}
      {dialog === "email" && createPortal(<EmailDialog onClose={() => setDialog(null)} />, document.body)}
      {dialog === "password" && createPortal(<PasswordDialog onClose={() => setDialog(null)} />, document.body)}
    </div>
  );
}

/** Hesap bilgilerim: ad, unvan, personel no, rol ve bölüm salt okunur; yalnızca e-posta (giriş adı) değiştirilir. */
function EmailDialog({ onClose }: { onClose: () => void }) {
  const { user, changeEmail } = useAuth();
  const toast = useToast();
  const [email, setEmail] = useState(user?.email ?? "");
  const [pw, setPw] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const changed = email.trim().toLowerCase() !== (user?.email ?? "");
  const save = async () => {
    setBusy(true); setError(null);
    try {
      const u = await changeEmail(email.trim(), pw);
      toast.success(`E-posta adresiniz ${u.email} olarak değiştirildi. Bundan sonra bu adresle giriş yapın.`);
      onClose();
    } catch (e) { setError(e); } finally { setBusy(false); }
  };
  if (!user) return null;
  const Row = ({ label, value }: { label: string; value: string }) => (
    <div className="flex justify-between gap-4 border-b border-stone-100 py-2 text-sm last:border-0"><span className="text-stone-500">{label}</span><span className="text-right text-stone-900">{value}</span></div>
  );
  return (
    <Modal open title="Hesap bilgilerim" onClose={onClose}
      footer={<>
        <button className="btn-outline" onClick={onClose}>Kapat</button>
        <button className="btn-primary" disabled={!changed || !pw || busy} onClick={save}>E-postayı kaydet</button>
      </>}>
      <div className="space-y-4">
        <div className="rounded-lg border border-stone-200 px-3">
          <Row label="Ad soyad" value={`${user.title ? user.title + " " : ""}${user.fullName}`} />
          <Row label="Personel no" value={user.staffNo || "—"} />
          <Row label="Rol" value={roleLabel[user.role]} />
          {user.departmentName && <Row label="Bölüm" value={user.departmentName} />}
        </div>
        <p className="text-xs text-stone-500">Ad, unvan ve personel numarasını bölüm başkanınız (bölüm başkanları için dekanlık) değiştirir.</p>
        <div>
          <label className="label">E-posta (giriş adresiniz)</label>
          <input className="input" type="email" value={email} onChange={(e) => setEmail(e.target.value)} autoComplete="email" />
        </div>
        {changed && (
          <div>
            <label className="label">Değişikliği onaylamak için mevcut şifreniz</label>
            <input className="input" type="password" value={pw} onChange={(e) => setPw(e.target.value)} autoComplete="current-password" />
          </div>
        )}
        <ErrorText error={error} />
      </div>
    </Modal>
  );
}

function PasswordDialog({ onClose }: { onClose: () => void }) {
  const { changePassword } = useAuth();
  const toast = useToast();
  const minLen = useSystemStatus().data?.passwordMinLength ?? 8;
  const [cur, setCur] = useState("");
  const [next, setNext] = useState("");
  const [again, setAgain] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const mismatch = again.length > 0 && next !== again;
  const save = async () => {
    setBusy(true); setError(null);
    try { await changePassword(cur, next); toast.success("Şifreniz değiştirildi."); onClose(); }
    catch (e) { setError(e); } finally { setBusy(false); }
  };
  return (
    <Modal open title="Şifre değiştir" onClose={onClose}
      footer={<>
        <button className="btn-outline" onClick={onClose}>Vazgeç</button>
        <button className="btn-primary" disabled={!cur || !next || next !== again || busy} onClick={save}>Şifreyi değiştir</button>
      </>}>
      <div className="space-y-4">
        <div><label className="label">Mevcut şifre</label><input className="input" type="password" value={cur} onChange={(e) => setCur(e.target.value)} autoComplete="current-password" /></div>
        <div><label className="label">Yeni şifre</label><input className="input" type="password" value={next} onChange={(e) => setNext(e.target.value)} autoComplete="new-password" />
          <p className="mt-1 text-xs text-stone-500">En az {minLen} karakter; harf ve rakam içermeli.</p></div>
        <div><label className="label">Yeni şifre (tekrar)</label><input className="input" type="password" value={again} onChange={(e) => setAgain(e.target.value)} autoComplete="new-password" />
          {mismatch && <p className="mt-1 text-xs text-red-600">Şifreler aynı değil.</p>}</div>
        <ErrorText error={error} />
      </div>
    </Modal>
  );
}
