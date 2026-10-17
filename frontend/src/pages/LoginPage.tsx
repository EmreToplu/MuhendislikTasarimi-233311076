import { useState, type FormEvent } from "react";
import { Navigate, useNavigate } from "react-router-dom";
import { api } from "../api/client";
import { useAuth } from "../auth/AuthContext";
import { Alert, ErrorText, Logo, Modal } from "../components/ui";

export default function LoginPage() {
  const { user, login } = useAuth();
  const navigate = useNavigate();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const [forgotOpen, setForgotOpen] = useState(false);

  if (user && !user.mustChangePassword) return <Navigate to="/" replace />;

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const u = await login(email, password);
      navigate(u.mustChangePassword ? "/sifre-degistir" : "/", { replace: true });
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  };

  return (
    <AuthShell>
      <form onSubmit={submit} className="space-y-4">
        <div>
          <label className="label" htmlFor="email">E-posta</label>
          <input id="email" type="email" className="input" autoComplete="username" required
            value={email} onChange={(e) => setEmail(e.target.value)} placeholder="ad.soyad@selcuk.edu.tr" />
        </div>
        <div>
          <label className="label" htmlFor="password">Şifre</label>
          <input id="password" type="password" className="input" autoComplete="current-password" required
            value={password} onChange={(e) => setPassword(e.target.value)} />
        </div>
        <ErrorText error={error} />
        <button className="btn-primary w-full py-2.5" disabled={busy}>{busy ? "Giriş yapılıyor…" : "Giriş Yap"}</button>
        <button type="button" className="w-full text-center text-sm text-stone-600 hover:text-brand-dark hover:underline"
          onClick={() => setForgotOpen(true)}>
          Şifremi unuttum
        </button>
      </form>
      <ForgotPasswordModal open={forgotOpen} onClose={() => setForgotOpen(false)} initialEmail={email} />
    </AuthShell>
  );
}

export function AuthShell({ children, title = "Sınav Değerlendirme Sistemi" }: { children: React.ReactNode; title?: string }) {
  return (
    <div className="flex min-h-screen items-center justify-center bg-brand-dark px-4 py-10">
      <div className="w-full max-w-md">
        <div className="mb-6 flex flex-col items-center text-center">
          <span className="rounded-full bg-white p-1.5 shadow-lg ring-4 ring-brand-gold">
            <Logo size={112} />
          </span>
          <h1 className="mt-4 text-xl font-semibold text-white">{title}</h1>
          <p className="text-sm text-brand-gold">Selçuk Üniversitesi</p>
        </div>
        <div className="card p-6">{children}</div>
      </div>
    </div>
  );
}

function ForgotPasswordModal({ open, onClose, initialEmail }: { open: boolean; onClose: () => void; initialEmail: string }) {
  const [email, setEmail] = useState(initialEmail);
  const [message, setMessage] = useState<string | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  const send = async () => {
    setBusy(true);
    setError(null);
    try {
      const res = await api.post<{ message: string }>("/auth/forgot-password", { email });
      setMessage(res.message);
    } catch (e) {
      setError(e);
    } finally {
      setBusy(false);
    }
  };

  const close = () => {
    setMessage(null);
    setError(null);
    onClose();
  };

  return (
    <Modal open={open} title="Şifre sıfırlama talebi" onClose={close}
      footer={message ? <button className="btn-primary" onClick={close}>Tamam</button> : (
        <>
          <button className="btn-outline" onClick={close}>Vazgeç</button>
          <button className="btn-primary" onClick={send} disabled={busy || !email}>Talep Gönder</button>
        </>
      )}>
      {message ? (
        <Alert kind="success">{message}</Alert>
      ) : (
        <div className="space-y-3">
          <p className="text-sm text-stone-600">
            Talebiniz yöneticinin onayına gönderilir. Onaylandığında şifreniz varsayılan sistem şifresine döner:
            <br />
            <b>e-postanızın @ öncesi + personel numaranız + *</b> (örn. ali12345*). İlk girişte yeni şifre belirlersiniz.
          </p>
          <input type="email" className="input" placeholder="E-posta adresiniz" value={email} onChange={(e) => setEmail(e.target.value)} />
          <ErrorText error={error} />
        </div>
      )}
    </Modal>
  );
}
