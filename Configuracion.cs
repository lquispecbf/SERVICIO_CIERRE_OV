namespace CBFOrdenesPendientes;

public sealed class ConfiguracionLogs
{
    public string Ruta { get; set; } = "Logs";
}

public sealed class ConfiguracionSAP
{
    public string CompanyDB { get; set; } = "SBO_CBF";
}

public sealed class ConfiguracionSQLServer
{
    public string CadenaConexion { get; set; } = "";
    public string CadenaConexionPT { get; set; } = "";
}

public sealed class ConfiguracionProgramacion
{
    public string HoraEjecucion { get; set; } = "08:00";
}

public sealed class ConfiguracionRutina
{
    public string CodigoRutina { get; set; } = "CIERRE_PEDIDO_AUTOMATICO";
    public int HorasMinimas { get; set; } = 24;
}
