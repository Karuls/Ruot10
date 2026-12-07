```bat
@echo off
chcp 65001 > nul
title FlowerShop Launcher

echo Запуск сервера...
start "FlowerShop Server" cmd /k "cd /d "%~dp0Server" && dotnet run"

timeout /t 2 /nobreak > nul

echo Запуск клиента...
start "FlowerShop Client" cmd /k "cd /d "%~dp0Client" && dotnet run"

echo Сервер и клиент запущены.
exit
```