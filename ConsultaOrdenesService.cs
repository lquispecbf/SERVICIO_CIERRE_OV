using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace CBFOrdenesPendientes;

public sealed record OrdenPendiente(IReadOnlyDictionary<string, object?> Campos)
{
    public string Obtener(params string[] nombres)
    {
        foreach (var nombre in nombres)
        {
            var coincidencia = Campos.FirstOrDefault(x =>
                string.Equals(x.Key, nombre, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(coincidencia.Key) && coincidencia.Value is not null)
                return Convert.ToString(coincidencia.Value, CultureInfo.InvariantCulture) ?? "";
        }
        return "";
    }
}

public sealed class ConsultaOrdenesService
{
    private readonly IOptionsMonitor<ConfiguracionSQLServer> _sql;
    private readonly IOptionsMonitor<ConfiguracionSAP> _sap;
    private readonly IOptionsMonitor<ConfiguracionRutina> _rutina;

    public ConsultaOrdenesService(
        IOptionsMonitor<ConfiguracionSQLServer> sql,
        IOptionsMonitor<ConfiguracionSAP> sap,
        IOptionsMonitor<ConfiguracionRutina> rutina)
    {
        _sql = sql;
        _sap = sap;
        _rutina = rutina;
    }

    public async Task<IReadOnlyList<OrdenPendiente>> EjecutarAsync(CancellationToken cancellationToken)
    {
        var cadenaConexion = _sql.CurrentValue.CadenaConexionPT;
        if (string.IsNullOrWhiteSpace(cadenaConexion))
            throw new InvalidOperationException("Falta ConfiguracionSQLServer:CadenaConexion en appsettings.json.");

        var companyDb = _sap.CurrentValue.CompanyDB?.Trim();
        if (string.IsNullOrWhiteSpace(companyDb) ||
            !companyDb.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            throw new InvalidOperationException("ConfiguracionSAP:CompanyDB debe ser un esquema válido, por ejemplo SBO_CBF.");

        var horasMinimas = _rutina.CurrentValue.HorasMinimas;
        if (horasMinimas < 24)
            throw new InvalidOperationException("ConfiguracionRutina:HorasMinimas debe ser 24 o mayor.");

        var resultados = new List<OrdenPendiente>();
        await using var conexion = new SqlConnection(cadenaConexion);
        await conexion.OpenAsync(cancellationToken);

        await using var comando = new SqlCommand("dbo.CBF_SP_PV_ACTUALIZAR_T_SK_ODOCS_WMS", conexion)
        {
            CommandType = CommandType.StoredProcedure,
            CommandTimeout = 300
        };
        comando.Parameters.Add("@HorasMinimas", SqlDbType.Int).Value = horasMinimas;
        comando.Parameters.Add("@BD_HANA", SqlDbType.VarChar, 100).Value = companyDb;

        await using var lector = await comando.ExecuteReaderAsync(cancellationToken);
        do
        {
            if (lector.FieldCount == 0)
                continue;

            var nombres = Enumerable.Range(0, lector.FieldCount)
                .Select(lector.GetName)
                .ToArray();

            var esResumen = nombres.Any(n =>
                n.IndexOf("TOTAL", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("ACTUALIZAD", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("RESUMEN", StringComparison.OrdinalIgnoreCase) >= 0);

            var pareceDetalle = nombres.Any(n =>
                n.IndexOf("DOCENTRY", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("DOCNUM", StringComparison.OrdinalIgnoreCase) >= 0 ||
                string.Equals(n, "OV", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(n, "NUMERO_ORDEN", StringComparison.OrdinalIgnoreCase));

            if (esResumen || !pareceDetalle)
                continue;

            var filasDeEsteResultado = new List<OrdenPendiente>();
            while (await lector.ReadAsync(cancellationToken))
            {
                var campos = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < lector.FieldCount; i++)
                    campos[lector.GetName(i)] = lector.IsDBNull(i) ? null : lector.GetValue(i);

                filasDeEsteResultado.Add(new OrdenPendiente(campos));
            }

            // El procedimiento puede devolver primero datos SAP y después el OUTPUT del UPDATE.
            // Se conserva el último resultado detallado, que corresponde a las filas actualizadas.
            resultados = filasDeEsteResultado;
        }
        while (await lector.NextResultAsync(cancellationToken));

        return resultados;
    }
}
