import { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import type { PasswordRequest, ResetStatus } from "../../api/types";
import { Alert, ErrorText, Spinner } from "../../components/ui";
import { TempPasswordModal } from "../../components/TempPasswordModal"; // [ROLLER]
import { useSystemStatus } from "../../components/SystemBanner"; // [YONETIM]

const SUBTABS: { id: ResetStatus; title: string }[] = [
  { id: "Pending", title: "Bekleyen" },
  { id: "Approved", title: "Onaylanan" },
  { id: "Rejected", title: "Reddedilen" },
];

const dt = (s: string | null) => (s ? new Date(s).toLocaleString("tr-TR", { dateStyle: "short", timeStyle: "short" }) : "—");

export default function PasswordRequestsTab() {
  const qc = useQueryClient();
  const policy = useSystemStatus();
  const [status, setStatus] = useState<ResetStatus>("Pending");
  const [info, setInfo] = useState<string | null>(null);
  const [temp, setTemp] = useState<{ name: string; password: string; expiresAt?: string | null } | null>(null); // [ROLLER] kullanıcı şifresini değiştirene kadar Öğretim Elemanları listesinden de görülebilir

  const list = useQuery({
    queryKey: ["pw-requests", status],
    queryFn: () => api.get<PasswordRequest[]>(`/admin/password-requests?status=${status}`),
  });

  const act = useMutation({
    mutationFn: ({ id, approve }: { id: number; approve: boolean }) =>
      approve
        ? api.post<{ newPassword: string; expiresAt?: string | null }>(`/admin/password-requests/${id}/approve`)
        : api.post<undefined>(`/admin/password-requests/${id}/reject`),
    onSuccess: (res, vars) => {
      const req = list.data?.find((r) => r.id === vars.id);
      if (vars.approve && res) {
        setTemp({ name: req?.fullName ?? "", password: res.newPassword, expiresAt: res.expiresAt });
        setInfo(`${req?.fullName} için şifre sıfırlandı. Geçici şifre bir kez gösterildi; kullanıcı ilk girişte yeni şifre belirleyecek.`);
      } else setInfo(`${req?.fullName} kullanıcısının talebi reddedildi.`);
      qc.invalidateQueries({ queryKey: ["pw-requests"] });
    },
  });

  return (
    <div data-tour="sifre-talepler" className="card p-6">
      <h2>Şifre sıfırlama talepleri</h2>
      <p className="mt-1 text-sm text-stone-600">
        Onaylanan talepte rastgele bir geçici şifre oluşturulur ({policy.data?.tempPasswordHours ?? 72} saat geçerli); şifreyi kullanıcıya yüz yüze ya da kurumsal kanaldan siz iletirsiniz. Kullanıcı şifresini değiştirene kadar Öğretim Elemanları listesindeki "Şifre bekliyor" etiketinden yeniden görebilirsiniz.
        Kullanıcı ilk girişte kendi şifresini belirler. Dekanlık ve bölüm başkanı hesaplarının talepleri sistem yöneticisi tarafından yönetim panelinden onaylanır.
      </p>

      <div className="mt-4 flex gap-1 border-b border-stone-200">
        {SUBTABS.map((t) => (
          <button key={t.id} onClick={() => { setStatus(t.id); setInfo(null); }}
            className={`-mb-px border-b-2 px-4 py-2 text-sm font-medium ${status === t.id ? "border-brand-gold text-brand-dark" : "border-transparent text-stone-500"}`}>
            {t.title}
          </button>
        ))}
      </div>

      <div className="mt-4 space-y-3">
        {info && <Alert kind="success">{info}</Alert>}
        <ErrorText error={act.error || list.error} />
      </div>

      {list.isLoading ? <Spinner /> : (
        <div className="mt-3 overflow-x-auto">
          <table className="table">
            <thead>
              <tr>
                <th>Öğretim üyesi</th>
                <th>E-posta</th>
                <th>Personel No</th>
                <th>Talep tarihi</th>
                {status !== "Pending" && <th>Sonuç tarihi</th>}
                {status === "Pending" && <th className="text-right">İşlem</th>}
              </tr>
            </thead>
            <tbody>
              {list.data!.map((r) => (
                <tr key={r.id}>
                  <td className="font-medium">{r.fullName}</td>
                  <td>{r.email}</td>
                  <td className="font-mono">{r.staffNo}</td>
                  <td>{dt(r.createdAt)}</td>
                  {status !== "Pending" && <td>{dt(r.resolvedAt)}</td>}
                  {status === "Pending" && (
                    <td className="text-right">
                      <div className="flex justify-end gap-2">
                        <button className="btn-danger btn-sm" disabled={act.isPending} onClick={() => act.mutate({ id: r.id, approve: false })}>Reddet</button>
                        <button className="btn-primary btn-sm" disabled={act.isPending} onClick={() => act.mutate({ id: r.id, approve: true })}>Onayla</button>
                      </div>
                    </td>
                  )}
                </tr>
              ))}
              {list.data!.length === 0 && (
                <tr><td colSpan={6} className="py-8 text-center text-stone-500">Bu sekmede talep yok.</td></tr>
              )}
            </tbody>
          </table>
        </div>
      )}
      <TempPasswordModal open={temp !== null} name={temp?.name ?? ""} password={temp?.password ?? ""} expiresAt={temp?.expiresAt} onClose={() => setTemp(null)} />
    </div>
  );
}
