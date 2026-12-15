@echo off
rem Пробна версия върху копие на данните, без синхронизация. Виж README.txt.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0preview.ps1" %*
