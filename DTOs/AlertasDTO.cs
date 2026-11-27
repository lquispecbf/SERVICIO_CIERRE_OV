namespace CBFOrdenesPendientes.DTOs;

public sealed class ConfiguracionRutinaDTO
{
    public bool Habilitado { get; set; } = true;
    public bool CanalCorreo { get; set; }
    public bool CanalIntranet { get; set; }
}

public sealed class ResultadoNotificacionIntranetDTO
{
    public long IdEvento { get; init; }
    public bool EventoNuevo { get; init; }
    public int NotificacionesCreadas { get; init; }
}

public sealed class SuscriptorCorreoDTO
{
    public string Correo { get; set; } = string.Empty;
    public string NombreCompleto { get; set; } = string.Empty;
}
