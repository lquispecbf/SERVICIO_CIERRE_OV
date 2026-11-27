using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using CBFOrdenesPendientes.DTOs;
using CBFOrdenesPendientes.Repositories;
using CBFOrdenesPendientes.Services;

namespace CBFOrdenesPendientes;

public sealed class Worker : BackgroundService
{
    private static readonly TimeSpan IntervaloRevision = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan IntervaloVersion = TimeSpan.FromSeconds(3);
    private static readonly JsonSerializerOptions JsonOpciones = new(JsonSerializerDefaults.Web);
    private readonly ILogger<Worker> _logger;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptionsMonitor<ConfiguracionLogs> _logs;
    private readonly IOptionsMonitor<ConfiguracionSAP> _sap;
    private readonly IOptionsMonitor<ConfiguracionProgramacion> _programacion;
    private readonly IOptionsMonitor<ConfiguracionRutina> _rutina;
    private readonly string _directorioMarcas;
    private readonly HashSet<DateOnly> _fechasIntentadas = new();
    private ConfiguracionRutinaDTO? _configActual;
    private int? _versionActual;
    private DateTime _ultimaLecturaVersion = DateTime.MinValue;
    private DateTime? _proximaAnunciada;

    public Worker(
        ILogger<Worker> logger,
        IServiceScopeFactory scopeFactory,
        IOptionsMonitor<ConfiguracionLogs> logs,
        IOptionsMonitor<ConfiguracionSAP> sap,
        IOptionsMonitor<ConfiguracionProgramacion> programacion,
        IOptionsMonitor<ConfiguracionRutina> rutina)
    {
        _logger = logger;
        _scopeFactory = scopeFactory;
        _logs = logs;
        _sap = sap;
        _programacion = programacion;
        _rutina = rutina;

        var rutaLogs = string.IsNullOrWhiteSpace(logs.CurrentValue.Ruta) ? "Logs" : logs.CurrentValue.Ruta;
        if (!Path.IsPathRooted(rutaLogs))
            rutaLogs = Path.Combine(AppContext.BaseDirectory, rutaLogs);
        _directorioMarcas = Path.Combine(rutaLogs, "ControlEjecucion");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Servicio iniciado. Hora local: {Hora}; zona: {Zona}; horario diario: {Programacion}; rutina: {Rutina}.",
            DateTime.Now,
            TimeZoneInfo.Local.Id,
            _programacion.CurrentValue.HoraEjecucion,
            _rutina.CurrentValue.CodigoRutina);

        Directory.CreateDirectory(_directorioMarcas);
        var estadoAnteriorHabilitado = (bool?)null;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ActualizarConfiguracionAsync(stoppingToken);

                if (_configActual?.Habilitado == false)
                {
                    if (estadoAnteriorHabilitado != false)
                        _logger.LogWarning("La rutina {Rutina} está deshabilitada en la configuración de alertas.", _rutina.CurrentValue.CodigoRutina);
                    estadoAnteriorHabilitado = false;
                    await Task.Delay(IntervaloRevision, stoppingToken);
                    continue;
                }

                estadoAnteriorHabilitado = true;
                if (!TimeOnly.TryParseExact(
                        _programacion.CurrentValue.HoraEjecucion,
                        "HH:mm",
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out var horaEjecucion))
                {
                    throw new InvalidOperationException("Programacion:HoraEjecucion debe tener formato HH:mm (24 horas).");
                }

                var ahora = DateTime.Now;
                var fechaHoy = DateOnly.FromDateTime(ahora);
                var fechaHoraProgramada = ahora.Date.Add(horaEjecucion.ToTimeSpan());
                var rutaMarca = ObtenerRutaMarca(fechaHoy);

                if (_fechasIntentadas.Contains(fechaHoy) || File.Exists(rutaMarca))
                {
                    _fechasIntentadas.Add(fechaHoy);
                    AnunciarProximaEjecucion(ahora.Date.AddDays(1).Add(horaEjecucion.ToTimeSpan()));
                }
                else if (ahora >= fechaHoraProgramada)
                {
                    _fechasIntentadas.Add(fechaHoy);
                    _proximaAnunciada = null;

                    if (IntentarCrearMarca(rutaMarca, ahora))
                    {
                        _logger.LogInformation(
                            "Inicia la ejecución diaria programada. Fecha local: {Fecha}; hora programada: {Hora}.",
                            fechaHoy.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                            horaEjecucion.ToString("HH:mm", CultureInfo.InvariantCulture));
                        await EjecutarUnaVezAsync(stoppingToken, _configActual);
                    }
                }
                else
                {
                    AnunciarProximaEjecucion(fechaHoraProgramada);
                }

                await Task.Delay(IntervaloRevision, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error en el planificador; se volverá a intentar.");
                await Task.Delay(IntervaloRevision, stoppingToken);
            }
        }

        _logger.LogInformation("Servicio de órdenes pendientes detenido.");
    }

    private async Task ActualizarConfiguracionAsync(CancellationToken cancellationToken)
    {
        var ahora = DateTime.Now;
        if (ahora - _ultimaLecturaVersion < IntervaloVersion)
            return;

        _ultimaLecturaVersion = ahora;
        using var scope = _scopeFactory.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IAlertasRepo>();
        var version = await repo.ObtenerVersionConfiguracionAsync(cancellationToken);
        var necesitaRecarga = _configActual is null ||
            (version.HasValue && version != _versionActual);

        if (!necesitaRecarga)
            return;

        _configActual = await repo.ObtenerConfiguracionRutinaAsync(
            _rutina.CurrentValue.CodigoRutina,
            cancellationToken);
        if (version.HasValue)
            _versionActual = version;

        _logger.LogInformation(
            "Configuración de alertas cargada. Versión: {Version}; rutina: {Rutina}; habilitada: {Habilitada}; correo: {Correo}; intranet: {Intranet}.",
            version?.ToString(CultureInfo.InvariantCulture) ?? "no disponible",
            _rutina.CurrentValue.CodigoRutina,
            _configActual.Habilitado,
            _configActual.CanalCorreo,
            _configActual.CanalIntranet);
    }

    private async Task EjecutarUnaVezAsync(
        CancellationToken cancellationToken,
        ConfiguracionRutinaDTO? configuracion)
    {
        var inicio = DateTime.Now;
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<IAlertasRepo>();
            var consulta = scope.ServiceProvider.GetRequiredService<ConsultaOrdenesService>();
            var email = scope.ServiceProvider.GetRequiredService<IEmailSenderOrdenes>();
            var codigoRutina = _rutina.CurrentValue.CodigoRutina;
            var config = configuracion ?? await repo.ObtenerConfiguracionRutinaAsync(codigoRutina, cancellationToken);

            if (!config.Habilitado)
            {
                _logger.LogWarning("La rutina {Rutina} está deshabilitada; se omite el SP.", codigoRutina);
                return;
            }

            var horasMinimas = _rutina.CurrentValue.HorasMinimas;
            _logger.LogInformation(
                "Ejecutando dbo.CBF_SP_PV_ACTUALIZAR_T_SK_ODOCS_WMS. Base HANA: {CompanyDB}; antigüedad mínima: {Horas} horas.",
                _sap.CurrentValue.CompanyDB,
                horasMinimas);

            var filas = await consulta.EjecutarAsync(cancellationToken);
            _logger.LogInformation("El procedimiento terminó. Órdenes actualizadas: {Cantidad}.", filas.Count);

            if (filas.Count == 0)
            {
                _logger.LogInformation("No hay órdenes que cumplan los filtros; no se enviarán correo ni alerta intranet.");
                return;
            }

            var fechaReferencia = DateTime.Today;
            if (config.CanalIntranet)
            {
                try
                {
                    var detalleJson = JsonSerializer.Serialize(new
                    {
                        HorasMinimas = horasMinimas,
                        Ordenes = filas.Select(x => x.Campos).ToArray()
                    }, JsonOpciones);
                    var titulo = $"Órdenes Cerradas Automaticamente: {filas.Count}";
                    var mensaje = CrearMensajeIntranet(filas);
                    var resultado = await repo.RegistrarNotificacionIntranetAsync(
                        codigoRutina,
                        fechaReferencia,
                        DateTime.Now,
                        filas.Count,
                        detalleJson,
                        titulo,
                        mensaje,
                        cancellationToken);

                    _logger.LogInformation(
                        "Alerta intranet registrada. Evento: {Evento}; nuevo: {Nuevo}; notificaciones: {Notificaciones}.",
                        resultado.IdEvento,
                        resultado.EventoNuevo,
                        resultado.NotificacionesCreadas);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "No se pudo registrar la alerta intranet de {Rutina}.", codigoRutina);
                }
            }
            else
            {
                _logger.LogInformation("Canal intranet deshabilitado para {Rutina}.", codigoRutina);
            }

            if (!config.CanalCorreo)
            {
                _logger.LogInformation("Canal de correo deshabilitado para {Rutina}.", codigoRutina);
                return;
            }

            var destinatarios = await repo.ObtenerSuscriptoresCorreoAsync(codigoRutina, cancellationToken);
            if (destinatarios.Count == 0)
            {
                _logger.LogWarning("No hay suscriptores de correo configurados para {Rutina}.", codigoRutina);
                return;
            }

            if (!await email.EnviarAsync(filas, destinatarios, cancellationToken))
                _logger.LogWarning("No se pudo enviar el correo de órdenes pendientes.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Falló la ejecución del procedimiento de órdenes pendientes.");
        }
        finally
        {
            _logger.LogInformation("Ciclo terminado en {Duracion:F1} segundos.", (DateTime.Now - inicio).TotalSeconds);
        }
    }

    private void AnunciarProximaEjecucion(DateTime fechaHora)
    {
        if (_proximaAnunciada == fechaHora)
            return;
        _logger.LogInformation(
            "Próxima ejecución: {FechaHora} ({Zona}).",
            fechaHora.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            TimeZoneInfo.Local.Id);
        _proximaAnunciada = fechaHora;
    }

    private string ObtenerRutaMarca(DateOnly fecha) =>
        Path.Combine(_directorioMarcas, $"EjecucionOrdenesPendientes_{fecha:yyyyMMdd}.done");

    private bool IntentarCrearMarca(string rutaMarca, DateTime fechaHora)
    {
        try
        {
            using var stream = new FileStream(rutaMarca, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var writer = new StreamWriter(stream);
            writer.Write(fechaHora.ToString("O", CultureInfo.InvariantCulture));
            return true;
        }
        catch (IOException) when (File.Exists(rutaMarca))
        {
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "No se pudo crear la marca diaria en {Ruta}.", rutaMarca);
            return true;
        }
    }

    private static string CrearMensajeIntranet(IReadOnlyList<OrdenPendiente> filas)
    {
        var muestra = filas.Take(8).Select(x =>
        {
            var numero = x.Obtener("DOCNUM_SAP", "DocNum", "OV", "NUMERO_ORDEN");
            return string.IsNullOrWhiteSpace(numero) ? x.Obtener("DOCENTRY_SAP", "DocEntry", "DOCENTRY") : $"OV {numero}";
        });
        var mensaje = $"Se detectaron {filas.Count} órdenes de venta SAP abiertas, sin envío WMS, con antigüedad mínima cumplida. {string.Join("; ", muestra)}";
        return mensaje.Length <= 1000 ? mensaje : mensaje[..997] + "...";
    }
}
