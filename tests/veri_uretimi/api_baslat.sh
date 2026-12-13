#!/bin/bash
# Üretim için API: sahte Gemini (5599), dakikalık sınır yok, kısa zaman aşımı.
pkill -f "dotnet SinavDegerlendirme.Api.dll"; pkill -f sahte_gemini.py; sleep 1
(nohup python3 -I "$(dirname "$0")"/sahte_gemini.py 5599 7 > /tmp/sahte_gemini.log 2>&1 &)
PGPASSWORD=postgres psql -h localhost -U postgres -d sinav_uretim -qc 'UPDATE "SystemSettings" SET "AiRetryDelaySeconds"=1'
cd "$(dirname "$0")/../.." && bash tests/araclar/api.sh sinav_uretim 5000 /tmp/api_uretim.log \
  Gemini__ApiKey="AIzaSyD-sahteanahtar-yalnizcauretim-C4uw" Gemini__Endpoint="http://127.0.0.1:5599/v1beta" \
  Gemini__TimeoutSeconds=5 Gemini__RequestsPerMinute=0 Gemini__TotalBudgetSeconds=120 && echo API_OK
