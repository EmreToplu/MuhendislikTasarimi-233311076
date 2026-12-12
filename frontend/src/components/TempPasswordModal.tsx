import { useState } from "react";
import { Alert, Modal } from "./ui";
import { useConfirm } from "./feedback";

/** "15.12.2026 14:00" biçimi. */
export const fmtExpiry = (iso?: string | null) =>
  iso ? new Date(iso).toLocaleString("tr-TR", { day: "2-digit", month: "2-digit", year: "numeric", hour: "2-digit", minute: "2-digit" }) : null;

/** Geçici şifrenin son geçerlilik zamanı geçmiş mi? (null: süresiz) */
export const isExpired = (iso?: string | null) => !!iso && new Date(iso).getTime() < Date.now();

/** İletim notu: şifre başkasına güvenli yoldan verilir. */
export function TempPasswordNote() {
  return (
    <p className="text-xs text-stone-500">
      Şifreyi kişiye yüz yüze ya da kurumsal kanaldan iletin; e-postayla düz metin göndermeyin. Kişi ilk girişte şifresini değiştirmek zorundadır.
    </p>
  );
}

/**
 * [ROLLER] Geçici şifre penceresi. Kullanıcı ilk girişte şifresini değiştirene kadar listedeki "Şifre bekliyor"
 * etiketinden yeniden açılabilir. Kopyala düğmesi vardır.
 */
export function TempPasswordModal({ open, name, password, expiresAt, expired, onRegenerate, busy, onClose }: {
  open: boolean;
  name: string;
  password: string;
  /** Geçici şifrenin son geçerlilik zamanı (UTC, ISO); yoksa süresiz. */
  expiresAt?: string | null;
  /** Süre dolmuşsa şifre gösterilmez; "Yeni geçici şifre üret" önerilir. */
  expired?: boolean;
  onRegenerate?: () => void;
  busy?: boolean;
  onClose: () => void;
}) {
  const [copied, setCopied] = useState(false);
  const confirm = useConfirm();
  const regenerate = async () => {
    if (await confirm({
      title: "Yeni geçici şifre üretilsin mi?",
      message: `${name} için yeni bir geçici şifre üretilecek. Önceki şifre ve açık oturumlar geçersiz olur.`,
      confirmText: "Üret",
    })) onRegenerate?.();
  };

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(password);
    } catch {
      // Pano erişimi yoksa (ör. http) eski yöntem
      const ta = document.createElement("textarea");
      ta.value = password;
      document.body.appendChild(ta);
      ta.select();
      document.execCommand("copy");
      ta.remove();
    }
    setCopied(true);
    setTimeout(() => setCopied(false), 2500);
  };

  return (
    <Modal open={open} title="Geçici şifre" onClose={onClose}
      footer={<>
        {onRegenerate && <button className="btn-outline" disabled={busy} onClick={regenerate}>Yeni geçici şifre üret</button>}
        <button className="btn-primary" onClick={onClose}>Kapat</button>
      </>}>
      <div className="space-y-4">
        {expired ? (
          <Alert kind="warning">
            <b>{name}</b> için geçici şifrenin süresi doldu. Yeni bir geçici şifre üretin.
          </Alert>
        ) : (
          <>
            <p className="text-sm text-stone-700">
              <b>{name}</b> için geçici şifre. Bu şifreyi kullanıcıya güvenli bir yolla iletin.
            </p>
            <div className="flex items-center gap-2 rounded-xl border border-orange-200 bg-orange-50 px-4 py-3">
              <code className="flex-1 select-all text-center font-mono text-xl font-semibold tracking-wider text-stone-900" data-testid="temp-password">{password}</code>
              <button className="btn-outline btn-sm" onClick={copy}>{copied ? "Kopyalandı" : "Kopyala"}</button>
            </div>
            {expiresAt && <p className="text-sm text-stone-700" data-testid="temp-expiry">Geçerlilik: {fmtExpiry(expiresAt)}'e kadar</p>}
            <TempPasswordNote />
          </>
        )}
      </div>
    </Modal>
  );
}
