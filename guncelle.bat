@echo off
chcp 65001 >nul
title Sinav Degerlendirme Sistemi
cd /d "%~dp0"

echo.
echo  Sinav Degerlendirme Sistemi baslatiliyor / guncelleniyor...
echo.

rem --- Docker Desktop calismiyorsa baslat ve hazir olmasini bekle
docker info >nul 2>&1
if not errorlevel 1 goto ready
echo  Docker Desktop aciliyor, lutfen bekleyin...
start "" "C:\Program Files\Docker\Docker\Docker Desktop.exe"
set tries=0

:wait
timeout /t 3 >nul
docker info >nul 2>&1
if not errorlevel 1 goto ready
set /a tries=tries+1
if %tries% lss 60 goto wait
echo.
echo  Docker Desktop baslatilamadi. Docker Desktop'i elle acip bu dosyayi tekrar calistirin.
pause
exit /b 1

:ready
rem --- Guncel kodu derle ve arka planda calistir (veriler korunur)
docker compose up -d --build
if not errorlevel 1 goto started

rem --- Eski ag ayarinda kalan konteyner varsa (ag adi degisince olur) konteynerleri
rem     kaldirip yeniden kur. "down" veritabani verilerine (pgdata) dokunmaz.
echo.
echo  Konteynerler yeniden kuruluyor (veriler korunur)...
docker compose down
docker compose up -d --build
if errorlevel 1 goto fail

:started

echo.
echo  Hazir! Tarayici aciliyor: http://localhost:8080
timeout /t 4 >nul
start "" http://localhost:8080
timeout /t 3 >nul
exit /b 0

:fail
echo.
echo  Bir hata olustu. Yukaridaki mesaji kopyalayip paylasin.
pause
exit /b 1
