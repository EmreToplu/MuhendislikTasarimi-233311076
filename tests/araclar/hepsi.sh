#!/bin/bash
# Bütün testler (yaklaşık 8 dk): birim, kabul (5400), rapor akışı (5403), yetki (5401), YZ anahtar yedek (5402, sahte Gemini),
# yönetim paneli (5410, sahte Bologna). Kullanım: (nohup bash tests/araclar/hepsi.sh > /tmp/hepsi.log 2>&1 &)
# Bitince: grep -E "Passed!|Failed!|Ozet|madde gecti|reddedildi|KALDI" /tmp/hepsi.log
# Not: bu sırada `dotnet build` çalıştırmayın (pkill API ile birlikte onu da durdurur).
source "$(dirname "$0")/ortam.sh"; R=$DEPO; A=$R/tests/araclar
service postgresql start >/dev/null 2>&1; sleep 1
grep -q bologna.selcuk /etc/hosts || echo "127.0.0.1 bologna.selcuk.edu.tr" >> /etc/hosts
rm -rf /tmp/veri_bak && cp -r $R/tests/kabul/veri /tmp/veri_bak
cd $R/backend && dotnet test SinavDegerlendirme.Tests 2>&1 | grep -E "Passed!|Failed!"; dotnet publish SinavDegerlendirme.Api -c Release -o /tmp/api >/dev/null 2>&1
dur(){ pkill -f "SinavDegerlendirme.Api"; sleep 1; }
db(){ PGPASSWORD=postgres psql -h localhost -U postgres -qc "DROP DATABASE IF EXISTS $1;" -c "CREATE DATABASE $1;"; }
dur; pkill -f "http.server 80"; pkill -f bologna_yavas
URL=http://bologna.selcuk.edu.tr/tr/Dersler/teknoloji-bilgisayar_muhendisligi-bilgisayar_muhendisligi-lisans
(cd $R/tests/kabul/veri/bologna && nohup python3 -m http.server 80 >/tmp/bk.log 2>&1 &)
db sinav_kabul; bash $A/api.sh sinav_kabul 5400 /tmp/api.log
cd $R && KABUL_BOLOGNA_URL=$URL timeout 600 python3 tests/kabul/kabul_testleri.py --base http://localhost:5400 --api-log /tmp/api.log --skip-unit 2>&1 | tail -1
dur; db sinav_rapor; bash $A/api.sh sinav_rapor 5403 /tmp/api_r.log
cd $R && KABUL_BOLOGNA_URL=$URL timeout 600 python3 tests/rapor/rapor_akisi_testi.py --base http://localhost:5403 --api-log /tmp/api_r.log 2>&1 | grep -E "KALDI|testi:|Error|Fail" -A1
dur; db sinav_yetki; bash $A/api.sh sinav_yetki 5401 /tmp/api_y.log
PGPASSWORD=postgres KABUL_BOLOGNA_URL=$URL timeout 600 python3 tests/yetki/yetki_testi.py --base http://localhost:5401 --api-log /tmp/api_y.log --db "host=localhost port=5432 dbname=sinav_yetki user=postgres password=postgres" 2>&1 | tail -2
dur; db sinav_yz; bash $A/api.sh sinav_yz 5402 /tmp/api_yz.log Gemini__Endpoint="http://127.0.0.1:5599/v1beta" Gemini__ApiKey=""
cd $R && KABUL_BOLOGNA_URL=$URL timeout 600 python3 tests/yz/anahtar_yedek_testi.py --base http://localhost:5402 --api-log /tmp/api_yz.log 2>&1 | grep -E "KALDI|testi:"
dur; pkill -f "http.server 80"; sleep 1
(nohup python3 $A/bologna_yavas.py 1 $R/tests/yonetim/veri/bologna >/tmp/bf.log 2>&1 &)
db sinav_bi; bash $A/api.sh sinav_bi 5410 /tmp/api_bi.log
cd $R && BOLOGNA_BIRIMLER_URL=http://bologna.selcuk.edu.tr/tr/Birimler timeout 600 python3 tests/yonetim/yonetim_testi.py --base http://localhost:5410 --api-log /tmp/api_bi.log 2>&1 | grep -E "KALDI|Yonetim paneli testi|testi:"
dur; pkill -f bologna_yavas
# kabul testi örnek dosyaları yeniden üretir; depodaki hâline döndür
rm -rf $R/tests/kabul/veri && cp -r /tmp/veri_bak $R/tests/kabul/veri
git -C $R checkout -- tests/kabul/veri 2>/dev/null; true
