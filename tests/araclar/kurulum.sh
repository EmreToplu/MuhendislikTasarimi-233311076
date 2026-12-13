#!/bin/bash
# Yeni bulut oturumunda bir kez: .NET 8, PostgreSQL, sahte Bologna adı, npm paketleri, Playwright, git imza ayarı.
# Kullanım: bash tests/araclar/kurulum.sh   (tekrar çalıştırmak zararsız; kurulu olanı atlar)
set -e
source "$(dirname "$0")/ortam.sh"
if [ ! -x /home/claude/dotnet/dotnet ]; then
  echo ".NET 8 kuruluyor"; curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/di.sh
  bash /tmp/di.sh --channel 8.0 --install-dir /home/claude/dotnet >/dev/null
fi
# apt listesi boş olabilir: paket kurulacaksa önce güncellenir
{ command -v psql && command -v ssh-keygen; } >/dev/null || apt-get update >/dev/null
if ! command -v psql >/dev/null; then echo "PostgreSQL kuruluyor"; apt-get install -y postgresql >/dev/null; fi
service postgresql start >/dev/null 2>&1 || true; sleep 2
su postgres -c "psql -qc \"ALTER USER postgres PASSWORD 'postgres';\"" >/dev/null 2>&1 || true
grep -q bologna.selcuk /etc/hosts || echo "127.0.0.1 bologna.selcuk.edu.tr" >> /etc/hosts
command -v ssh-keygen >/dev/null || apt-get install -y openssh-client >/dev/null
[ -d "$DEPO/frontend/node_modules" ] || (cd "$DEPO/frontend" && npm ci --no-audit --no-fund >/dev/null)
python3 -c "import playwright" 2>/dev/null || pip install --break-system-packages -q playwright
python3 -m playwright install chromium >/dev/null 2>&1 || true
# Commit kimliği ve imza (her iki depoda): yalnızca Emre Toplu, SSH imzası
for d in "$DEPO" "$PANEL"; do
  [ -d "$d/.git" ] || continue
  git -C "$d" config user.name "Emre Toplu"; git -C "$d" config user.email "topluemre@outlook.com"
  git -C "$d" config gpg.format ssh; git -C "$d" config gpg.ssh.program /usr/bin/ssh-keygen
  git -C "$d" config user.signingkey /root/.ssh/imza_emretoplu.pub; git -C "$d" config commit.gpgsign true
done
if [ ! -f /root/.ssh/imza_emretoplu ]; then
  echo "UYARI: /root/.ssh/imza_emretoplu yok. Commit imzası için yeni anahtar üretin (ssh-keygen -t ed25519 -f /root/.ssh/imza_emretoplu -N '' -C topluemre@outlook.com)"
  echo "       ve açık anahtarı kullanıcıya verin: GitHub > Settings > SSH and GPG keys > New SSH key > Key type: Signing Key."
fi
dotnet --version >/dev/null && echo "Kurulum tamam: dotnet $(dotnet --version), $(psql --version | head -1)"
