@echo off
setlocal
set SERVICE_NAME=CIERRE_PEDIDO_AUTOMATICO
sc stop "%SERVICE_NAME%"
sc delete "%SERVICE_NAME%"
echo Servicio desinstalado (o eliminado al completar el apagado).
pause
