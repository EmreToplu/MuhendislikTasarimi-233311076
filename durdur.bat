@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo Sistem durduruluyor (veriler silinmez)...
docker compose stop
timeout /t 3 >nul
