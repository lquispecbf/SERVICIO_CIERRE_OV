using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using CBFOrdenesPendientes.DTOs;

namespace CBFOrdenesPendientes.Repositories;

public interface IAlertasRepo
{
    Task<int?> ObtenerVersionConfiguracionAsync(CancellationToken cancellationToken);
    Task<ConfiguracionRutinaDTO> ObtenerConfiguracionRutinaAsync(string codigoRutina, CancellationToken cancellationToken);
    Task<IReadOnlyList<SuscriptorCorreoDTO>> ObtenerSuscriptoresCorreoAsync(string codigoRutina, CancellationToken cancellationToken);
    Task<ResultadoNotificacionIntranetDTO> RegistrarNotificacionIntranetAsync(
        string codigoRutina,
        DateTime fechaReferencia,
        DateTime fechaDeteccion,
        int cantidadOrdenes,
        string detalleJson,
        string titulo,
        string mensaje,
        CancellationToken cancellationToken);
}

public sealed class AlertasRepo : IAlertasRepo
{
    private readonly string _cadenaConexion;
    private readonly ILogger<AlertasRepo> _logger;

    public AlertasRepo(
        IOptionsMonitor<ConfiguracionSQLServer> sql,
        ILogger<AlertasRepo> logger)
    {
        _cadenaConexion = sql.CurrentValue.CadenaConexion;
        _logger = logger;
    }

    public async Task<int?> ObtenerVersionConfiguracionAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_cadenaConexion))
            return null;

        try
        {
            await using var conexion = new SqlConnection(_cadenaConexion);
            await conexion.OpenAsync(cancellationToken);
            await using var comando = new SqlCommand("dbo.SP_OBTENER_VERSION_CONFIG_ALERTAS", conexion)
            {
                CommandType = CommandType.StoredProcedure,
                CommandTimeout = 15
            };
            await using var lector = await comando.ExecuteReaderAsync(cancellationToken);
            if (await lector.ReadAsync(cancellationToken) && !lector.IsDBNull(lector.GetOrdinal("VERSION_CONFIG")))
                return Convert.ToInt32(lector["VERSION_CONFIG"]);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "No se pudo consultar VERSION_CONFIG; se conserva la configuración cargada.");
        }
        return null;
    }

    public async Task<ConfiguracionRutinaDTO> ObtenerConfiguracionRutinaAsync(
        string codigoRutina,
        CancellationToken cancellationToken)
    {
        var config = new ConfiguracionRutinaDTO();
        if (string.IsNullOrWhiteSpace(_cadenaConexion))
            return config;

        try
        {
            await using var conexion = new SqlConnection(_cadenaConexion);
            await conexion.OpenAsync(cancellationToken);
            await using var comando = new SqlCommand("dbo.SP_OBTENER_CONFIG_RUTINA", conexion)
            {
                CommandType = CommandType.StoredProcedure,
                CommandTimeout = 30
            };
            comando.Parameters.Add("@CODIGO_RUTINA", SqlDbType.VarChar, 50).Value = codigoRutina;

            await using var lector = await comando.ExecuteReaderAsync(cancellationToken);
            if (await lector.ReadAsync(cancellationToken))
            {
                config.Habilitado = LeerBooleano(lector, "HABILITADO", true);
                config.CanalCorreo = LeerBooleano(lector, "CANAL_CORREO", false);
                config.CanalIntranet = LeerBooleano(lector, "CANAL_INTRANET", false);
            }
            else
            {
                _logger.LogWarning(
                    "No existe configuración de alerta para {CodigoRutina}; correo e intranet no se enviarán hasta registrar la rutina.",
                    codigoRutina);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "No se pudo leer la configuración para {CodigoRutina}.", codigoRutina);
        }
        return config;
    }

    public async Task<IReadOnlyList<SuscriptorCorreoDTO>> ObtenerSuscriptoresCorreoAsync(
        string codigoRutina,
        CancellationToken cancellationToken)
    {
        var destinatarios = new List<SuscriptorCorreoDTO>();
        if (string.IsNullOrWhiteSpace(_cadenaConexion))
            return destinatarios;

        try
        {
            await using var conexion = new SqlConnection(_cadenaConexion);
            await conexion.OpenAsync(cancellationToken);
            await using var comando = new SqlCommand("dbo.SP_OBTENER_SUSCRIPTORES_RUTINA_CORREO", conexion)
            {
                CommandType = CommandType.StoredProcedure,
                CommandTimeout = 30
            };
            comando.Parameters.Add("@CODIGO_RUTINA", SqlDbType.VarChar, 50).Value = codigoRutina;

            await using var lector = await comando.ExecuteReaderAsync(cancellationToken);
            var ordinalCorreo = lector.GetOrdinal("CORREO");
            var ordinalNombre = BuscarOrdinal(lector, "NOMBRE_COMPLETO");
            while (await lector.ReadAsync(cancellationToken))
            {
                var correo = lector.IsDBNull(ordinalCorreo) ? "" : lector.GetValue(ordinalCorreo).ToString()?.Trim() ?? "";
                if (correo.Length == 0 || !correo.Contains('@'))
                    continue;

                destinatarios.Add(new SuscriptorCorreoDTO
                {
                    Correo = correo,
                    NombreCompleto = ordinalNombre < 0 || lector.IsDBNull(ordinalNombre)
                        ? ""
                        : lector.GetValue(ordinalNombre).ToString()?.Trim() ?? ""
                });
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "No se pudieron cargar los suscriptores de correo para {CodigoRutina}.", codigoRutina);
        }

        return destinatarios
            .GroupBy(x => x.Correo, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.First())
            .ToArray();
    }

    public async Task<ResultadoNotificacionIntranetDTO> RegistrarNotificacionIntranetAsync(
        string codigoRutina,
        DateTime fechaReferencia,
        DateTime fechaDeteccion,
        int cantidadOrdenes,
        string detalleJson,
        string titulo,
        string mensaje,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_cadenaConexion))
            throw new InvalidOperationException("Falta ConfiguracionSQLServer:CadenaConexion.");

        await using var conexion = new SqlConnection(_cadenaConexion);
        await conexion.OpenAsync(cancellationToken);
        await using var comando = new SqlCommand("dbo.SP_REGISTRAR_ALERTA_ORDENES_PENDIENTES", conexion)
        {
            CommandType = CommandType.StoredProcedure,
            CommandTimeout = 60
        };

        comando.Parameters.Add("@CODIGO_RUTINA", SqlDbType.VarChar, 50).Value = codigoRutina;
        comando.Parameters.Add("@FECHA_REFERENCIA", SqlDbType.Date).Value = fechaReferencia.Date;
        comando.Parameters.Add("@FECHA_DETECCION", SqlDbType.DateTime).Value = fechaDeteccion;
        comando.Parameters.Add("@CANTIDAD_ORDENES", SqlDbType.Int).Value = cantidadOrdenes;
        comando.Parameters.Add("@DETALLE_JSON", SqlDbType.NVarChar, -1).Value = detalleJson;
        comando.Parameters.Add("@TITULO", SqlDbType.VarChar, 200).Value = titulo;
        comando.Parameters.Add("@MENSAJE", SqlDbType.VarChar, 1000).Value = mensaje;

        var idEvento = comando.Parameters.Add("@ID_EVENTO", SqlDbType.BigInt);
        idEvento.Direction = ParameterDirection.Output;
        var eventoNuevo = comando.Parameters.Add("@EVENTO_NUEVO", SqlDbType.Bit);
        eventoNuevo.Direction = ParameterDirection.Output;
        var notificaciones = comando.Parameters.Add("@NOTIFICACIONES_CREADAS", SqlDbType.Int);
        notificaciones.Direction = ParameterDirection.Output;

        await comando.ExecuteNonQueryAsync(cancellationToken);
        return new ResultadoNotificacionIntranetDTO
        {
            IdEvento = idEvento.Value == DBNull.Value ? 0 : Convert.ToInt64(idEvento.Value),
            EventoNuevo = eventoNuevo.Value != DBNull.Value && Convert.ToBoolean(eventoNuevo.Value),
            NotificacionesCreadas = notificaciones.Value == DBNull.Value
                ? 0
                : Convert.ToInt32(notificaciones.Value)
        };
    }

    private static bool LeerBooleano(SqlDataReader lector, string nombre, bool defecto)
    {
        var ordinal = BuscarOrdinal(lector, nombre);
        return ordinal < 0 || lector.IsDBNull(ordinal)
            ? defecto
            : Convert.ToBoolean(lector.GetValue(ordinal));
    }

    private static int BuscarOrdinal(SqlDataReader lector, string nombre)
    {
        for (var i = 0; i < lector.FieldCount; i++)
            if (string.Equals(lector.GetName(i), nombre, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }
}
