#!/bin/bash
# API'yi durdurur, temiz tabanı yeniden kurar, API'yi başlatır.
pkill -f "dotnet SinavDegerlendirme.Api.dll"; sleep 1
bash "$(dirname "$0")"/hazirla.sh >/dev/null
cd "$(dirname "$0")/../.." && bash tests/araclar/api.sh sinav_uretim 5000 /tmp/api_uretim.log Gemini__ApiKey="" Gemini__Endpoint="http://127.0.0.1:5599/v1beta" && echo API_OK
rm -f "$(dirname "$0")"/saat.jsonl
