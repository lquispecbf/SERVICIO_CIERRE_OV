# CBFOrdenesPendietes

Servicio Worker .NET 8 para Windows. Cada día a las 08:00, hora local del servidor, ejecuta dbo.CBF_SP_PV_ACTUALIZAR_T_SK_ODOCS_WMS en SQL Server. El SP consulta SAP HANA con el mínimo configurable de 24 horas y actualiza las órdenes que cumplan las condiciones en T_SK_ODOCS.

Si el SP devuelve órdenes actualizadas, el servicio procesa los canales habilitados para la rutina CIERRE_PEDIDO_AUTOMATICO:
- Correo para los suscriptores activos de la rutina.
- Notificación en la intranet para los suscriptores con alertas intranet activas.

## Configuración

appsettings.json usa la conexión SQL Server y SMTP del servicio PRODUCTOS_SINVENTA como punto de partida. Se conserva como configuración local y está excluido de Git porque contiene credenciales. appsettings.example.json muestra las claves necesarias.

- ConfiguracionSQLServer.CadenaConexion: conexión a CBF_TEST, donde están el SP principal y las tablas/procedimientos de alertas.
- ConfiguracionSAP.CompanyDB: esquema SAP HANA; valor inicial SBO_CBF.
- ConfiguracionRutina.HorasMinimas: mínimo de horas de antigüedad; valor inicial 24 y mínimo 24.
- ConfiguracionRutina.CodigoRutina: CIERRE_PEDIDO_AUTOMATICO.
- Programacion.HoraEjecucion: hora local en formato HH:mm; valor inicial 08:00.
- SmtpSettings: servidor y cuenta SMTP usados por la aplicación de referencia.
- ConfiguracionLogs.Ruta: carpeta de logs.

Los valores de HorasMinimas, CompanyDB y SMTP se recargan desde appsettings.json. El servicio revisa el reloj local cada dos segundos y evita repetir la rutina en el mismo día usando una marca en Logs\ControlEjecucion. Si el servicio inicia después de las 08:00 y aún no hay marca de ejecución, ejecuta la rutina ese día.

## Preparación de SQL y alertas

1. Verificar que dbo.CBF_SP_PV_ACTUALIZAR_T_SK_ODOCS_WMS exista en CBF_TEST y acepte los parámetros @HorasMinimas y @BD_HANA.
2. Ejecutar SQL.sql en CBF_TEST para instalar dbo.SP_REGISTRAR_ALERTA_ORDENES_PENDIENTES.
3. En la configuración de alertas existente, registrar y habilitar la rutina CIERRE_PEDIDO_AUTOMATICO, activar los canales correo/intranet y asignar suscriptores. La rutina usa SP_OBTENER_CONFIG_RUTINA, SP_OBTENER_VERSION_CONFIG_ALERTAS y SP_OBTENER_SUSCRIPTORES_RUTINA_CORREO del sistema existente.
4. Publicar e instalar el servicio.

La alerta y el correo se envían únicamente cuando el SP principal devuelve filas. En la intranet se guarda el detalle JSON completo de las órdenes.

## Publicación e instalación

Desde esta carpeta:

    dotnet publish .\CBFOrdenesPendietes.csproj -c Release -r win-x64 --self-contained false -o .\publish

Asegurarse de que publish\appsettings.json tenga la conexión SQL y SMTP correctas. Luego ejecutar instalar.bat como administrador. El servicio de Windows CIERRE_PEDIDO_AUTOMATICO queda configurado para inicio automático y revisa el horario diario.

## Logs

Se genera Logs\CBFOrdenesPendientes-YYYYMMDD.log. El proceso registra el horario, cantidad de filas actualizadas, canales de alerta, fallos y duración de cada ejecución.
