@echo off
setlocal

set SERVICE_NAME=CIERRE_PEDIDO_AUTOMATICO
set SERVICE_DISPLAY_NAME=CBF_CierreOVPendientesPV
set SERVICE_DESCRIPTION=Actualiza diariamente las ordenes SAP abiertas sin envio WMS y envia correo y alertas.
set SERVICE_EXE=%~dp0CBFOrdenesPendietes.exe

if not exist "%SERVICE_EXE%" (
    echo ERROR: No se encontro "%SERVICE_EXE%". Publique primero la aplicacion en esta carpeta.
    pause
    exit /b 1
)

if not exist "%~dp0appsettings.json" (
    echo ERROR: Falta appsettings.json. Copie y complete la configuracion antes de instalar.
    pause
    exit /b 1
)

sc stop "%SERVICE_NAME%" >nul 2>&1
sc delete "%SERVICE_NAME%" >nul 2>&1
sc create "%SERVICE_NAME%" binPath= "\"%SERVICE_EXE%\"" start= auto DisplayName= "%SERVICE_DISPLAY_NAME%"
if errorlevel 1 (
    echo ERROR: No se pudo crear el servicio. Ejecute este archivo como administrador.
    pause
    exit /b 1
)
sc description "%SERVICE_NAME%" "%SERVICE_DESCRIPTION%"
sc start "%SERVICE_NAME%"

echo.
echo Servicio instalado e iniciado. La ejecucion diaria esta programada a las 08:00.
pause
