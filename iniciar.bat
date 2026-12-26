@echo off
title Sabor Urbano - Gestor de Pedidos
echo ========================================================
echo   Iniciando Sabor Urbano - Gestor de Pedidos
echo ========================================================
echo.

where sqllocaldb >nul 2>&1
if %errorlevel%==0 (
    echo [1/2] Iniciando base de datos local...
    sqllocaldb start MSSQLLocalDB >nul 2>&1
)

echo [2/2] Iniciando servidor web en http://localhost:5080 ...
start "" "http://localhost:5080"
dotnet run -c Release --launch-profile http
pause
