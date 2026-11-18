@echo off
chcp 65001 >nul
cd /d "%~dp0"
rem Kullanim: yedekle.bat          (aninda yedek alir, sonunda bekler)
rem           yedekle.bat sessiz   (baska betiklerden cagrilir, beklemez)

echo.
echo  Veritabani yedegi aliniyor...
echo.

docker info >nul 2>&1
if errorlevel 1 (
  echo  Docker calismiyor. Once guncelle.bat ile sistemi baslatin.
  if /i not "%~1"=="sessiz" pause
  exit /b 1
)

rem --- Yedek hizmeti calismiyorsa baslat
docker compose up -d backup
if errorlevel 1 goto fail

rem --- pg_dump -Fc: ./yedekler/sinav_YYYYMMDD_HHMM.dump
docker compose exec -T backup sh -c "f=/backups/sinav_$(date +%%Y%%m%%d_%%H%%M).dump; pg_dump -Fc -f $f.tmp && mv $f.tmp $f && echo Yedek: $f"
if errorlevel 1 goto fail

echo.
echo  Tamam. Yedekler "yedekler" klasorundedir:
dir /b /o-d yedekler\sinav_*.dump 2>nul
if /i not "%~1"=="sessiz" (
  timeout /t 5 >nul
)
exit /b 0

:fail
echo.
echo  Yedek alinamadi. Yukaridaki mesaji kopyalayip paylasin.
if /i not "%~1"=="sessiz" pause
exit /b 1
