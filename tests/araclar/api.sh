#!/bin/bash
# Yayımlanmış API'yi (/tmp/api) başlatır. Kullanım: api.sh <veritabanı> <port> <günlük> [ek ortam değişkenleri...]
# Önce: dotnet publish backend/SinavDegerlendirme.Api -c Release -o /tmp/api
source "$(dirname "$0")/ortam.sh"
db=$1; port=$2; log=$3; shift 3
PGPASSWORD=postgres psql -h localhost -U postgres -qtc "SELECT 1 FROM pg_database WHERE datname='$db'" | grep -q 1 \
  || PGPASSWORD=postgres psql -h localhost -U postgres -qc "CREATE DATABASE $db;"
(cd /tmp/api && env ConnectionStrings__Default="Host=localhost;Port=5432;Database=$db;Username=postgres;Password=postgres" \
  Jwt__Key="test-anahtari-en-az-32-karakter-olmali-0123456789" ASPNETCORE_URLS="http://localhost:$port" "$@" \
  nohup dotnet SinavDegerlendirme.Api.dll > "$log" 2>&1 &)
for i in $(seq 1 60); do curl -s "localhost:$port/api/system/status" >/dev/null && exit 0; sleep 1; done
echo "API $port açılmadı, günlük: $log"; exit 1
