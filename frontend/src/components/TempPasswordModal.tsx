import { useState } from "react";
import { Alert, Modal } from "./ui";

/**
 * [ROLLER] Geçici şifre penceresi: şifre yalnızca bir kez gösterilir (sunucuda yalnızca özeti saklanır).
 * Kopyala düğmesi vardır; pencere kapatıldığında şifre bir daha görülemez.
 */
export function TempPasswordModal({ open, name, password, onClose }: {
  open: boolean;
  name: string;
  password: string;
  onClose: () => void;
}) {
  const [copied, setCopied] = useState(false);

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
      footer={<button className="btn-primary" onClick={onClose}>Kaydettim, kapat</button>}>
      <div className="space-y-4">
        <p className="text-sm text-stone-700">
          <b>{name}</b> için geçici şifre oluşturuldu. Bu şifreyi kullanıcıya güvenli bir yolla iletin.
        </p>
        <div className="flex items-center gap-2 rounded-xl border border-orange-200 bg-orange-50 px-4 py-3">
          <code className="flex-1 select-all text-center font-mono text-xl font-semibold tracking-wider text-stone-900" data-testid="temp-password">{password}</code>
          <button className="btn-outline btn-sm" onClick={copy}>{copied ? "Kopyalandı" : "Kopyala"}</button>
        </div>
        <Alert kind="warning">
          Bu şifre <b>yalnızca bir kez</b> gösterilir; pencereyi kapattıktan sonra tekrar görüntülenemez. Kullanıcı ilk girişte kendi şifresini belirlemek zorundadır.
        </Alert>
      </div>
    </Modal>
  );
}
