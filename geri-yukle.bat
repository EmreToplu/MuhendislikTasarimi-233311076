@echo off
chcp 65001 >nul
cd /d "%~dp0"
rem Kullanim: geri-yukle.bat yedekler\sinav_20261118_0230.dump

if "%~1"=="" (
  echo.
  echo  Kullanim: geri-yukle.bat ^<yedek dosyasi^>
  echo  Ornek:    geri-yukle.bat yedekler\sinav_20261118_0230.dump
  echo.
  echo  Mevcut yedekler:
  dir /b /o-d yedekler\sinav_*.dump 2>nul
  pause
  exit /b 1
)
if not exist "%~1" (
  echo.
  echo  Dosya bulunamadi: %~1
  pause
  exit /b 1
)

docker info >nul 2>&1
if errorlevel 1 (
  echo.
  echo  Docker calismiyor. Once guncelle.bat ile sistemi baslatin.
  pause
  exit /b 1
)

echo.
echo  DIKKAT: Veritabaninin MEVCUT icerigi silinir ve su yedekle degistirilir:
echo    %~f1
echo  Sistem geri yukleme boyunca durdurulur. Geri yuklemeden hemen once guncel durumun
echo  ek bir yedegi otomatik alinir.
echo.
set /p onay= Devam etmek icin EVET yazin: 
if /i not "%onay%"=="EVET" (
  echo  Vazgecildi, hicbir sey degistirilmedi.
  pause
  exit /b 1
)

echo.
echo  [1/5] Guvenlik yedegi aliniyor...
call "%~dp0yedekle.bat" sessiz
if errorlevel 1 (
  echo  Guvenlik yedegi alinamadi; geri yukleme iptal edildi.
  pause
  exit /b 1
)

echo  [2/5] API durduruluyor...
docker compose stop api
if errorlevel 1 goto fail

echo  [3/5] Yedek veritabani sunucusuna kopyalaniyor...
docker compose cp "%~f1" db:/tmp/geri.dump
if errorlevel 1 goto fail_start

echo  [4/5] Veritabani geri yukleniyor (pg_restore --clean --if-exists)...
docker compose exec -T db pg_restore -U postgres -d sinav_degerlendirme --clean --if-exists --no-owner /tmp/geri.dump
if errorlevel 1 (
  echo.
  echo  pg_restore uyari/hata bildirdi. Yukaridaki mesajlari inceleyin; "does not exist" turu
  echo  uyarilar --clean sirasinda normaldir. Sistem yine de baslatiliyor.
)
docker compose exec -T db rm -f /tmp/geri.dump

echo  [5/5] API baslatiliyor...
docker compose start api
if errorlevel 1 goto fail

echo.
echo  Geri yukleme tamamlandi. Sistem: http://localhost:8080
echo  Giris yapip verileri kontrol edin. Geri almak isterseniz guvenlik yedegi "yedekler" klasorundedir.
timeout /t 5 >nul
exit /b 0

:fail_start
docker compose start api >nul 2>&1
:fail
echo.
echo  Bir hata olustu. Yukaridaki mesaji kopyalayip paylasin. Veritabani degistirilmemis olabilir.
pause
exit /b 1
