import { useState, type FormEvent } from "react";
import { Navigate, useNavigate } from "react-router-dom";
import { api } from "../api/client";
import { useAuth } from "../auth/AuthContext";
import { Alert, ErrorText, Modal } from "../components/ui";
import { AuthButton, AuthError, AuthField, AuthShell } from "../components/AuthShell";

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
    <AuthShell title="Giriş yapın" subtitle="Kurumsal e-posta adresiniz ve şifrenizle devam edin.">
      <form onSubmit={submit} className="space-y-5">
        <AuthField id="email" label="E-posta" icon="mail" type="email" autoComplete="username" required autoFocus
          value={email} onChange={(e) => setEmail(e.target.value)} placeholder="ad.soyad@selcuk.edu.tr" />
        <AuthField id="password" label="Şifre" icon="lock" type="password" autoComplete="current-password" required
          value={password} onChange={(e) => setPassword(e.target.value)} placeholder="••••••••"
          action={
            <button type="button" onClick={() => setForgotOpen(true)}
              className="text-sm font-medium text-stone-500 transition hover:text-stone-900">
              Şifremi unuttum
            </button>
          } />
        <AuthError error={error} />
        <div className="pt-1">
          <AuthButton busy={busy}>{busy ? "Giriş yapılıyor…" : "Giriş yap"}</AuthButton>
        </div>
      </form>
      <p className="mt-8 text-sm text-stone-500">
        Hesabınız yok mu? Sistem yöneticinizden hesap açılmasını isteyin.
      </p>
      <ForgotPasswordModal open={forgotOpen} onClose={() => setForgotOpen(false)} initialEmail={email} />
    </AuthShell>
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
