using System.Net;
using System.Net.Mail;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using CBFOrdenesPendientes.Configuration;
using CBFOrdenesPendientes.DTOs;

namespace CBFOrdenesPendientes.Services;

public interface IEmailSenderOrdenes
{
    Task<bool> EnviarAsync(
        IReadOnlyList<OrdenPendiente> ordenes,
        IReadOnlyList<SuscriptorCorreoDTO> destinatarios,
        CancellationToken cancellationToken);
}

public sealed class EmailSenderOrdenes : IEmailSenderOrdenes
{
    private readonly IOptionsMonitor<SmtpSettings> _smtp;
    private readonly ILogger<EmailSenderOrdenes> _logger;

    public EmailSenderOrdenes(
        IOptionsMonitor<SmtpSettings> smtp,
        ILogger<EmailSenderOrdenes> logger)
    {
        _smtp = smtp;
        _logger = logger;
    }

    public async Task<bool> EnviarAsync(
        IReadOnlyList<OrdenPendiente> ordenes,
        IReadOnlyList<SuscriptorCorreoDTO> destinatarios,
        CancellationToken cancellationToken)
    {
        if (ordenes.Count == 0 || destinatarios.Count == 0)
            return false;

        var smtp = _smtp.CurrentValue;
        if (string.IsNullOrWhiteSpace(smtp.Host) ||
            string.IsNullOrWhiteSpace(smtp.From) ||
            string.IsNullOrWhiteSpace(smtp.Password) ||
            smtp.Port <= 0)
        {
            _logger.LogWarning("Configuración SMTP incompleta; no se enviará el correo.");
            return false;
        }

        try
        {
            using var mensaje = new MailMessage
            {
                From = new MailAddress(smtp.From.Trim(), smtp.FromName),
                Subject = $"Alerta: {ordenes.Count} Órdenes Cerradas",
                Body = ConstruirHtml(ordenes),
                IsBodyHtml = true,
                SubjectEncoding = Encoding.UTF8,
                BodyEncoding = Encoding.UTF8
            };

            foreach (var destinatario in destinatarios)
            {
                if (string.IsNullOrWhiteSpace(destinatario.Correo))
                    continue;
                try
                {
                    mensaje.To.Add(new MailAddress(destinatario.Correo.Trim()));
                }
                catch (FormatException)
                {
                    _logger.LogWarning("Se omitió un suscriptor con correo no válido.");
                }
            }

            if (mensaje.To.Count == 0)
                return false;

            using var cliente = new SmtpClient(smtp.Host.Trim(), smtp.Port)
            {
                EnableSsl = smtp.EnableSsl,
                UseDefaultCredentials = false,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                Timeout = 20000
            };
            if (!string.IsNullOrWhiteSpace(smtp.User))
                cliente.Credentials = new NetworkCredential(smtp.User.Trim(), smtp.Password);

            await cliente.SendMailAsync(mensaje, cancellationToken);
            _logger.LogInformation("Correo de órdenes pendientes enviado a {Cantidad} destinatarios.", mensaje.To.Count);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "No se pudo enviar el correo de órdenes pendientes.");
            return false;
        }
    }




    private static string ConstruirHtml(IReadOnlyList<OrdenPendiente> ordenes)
    {
        var sb = new StringBuilder();

        var listaOrdenes = ordenes ?? Array.Empty<OrdenPendiente>();

        var fechaEjecucion = DateTime.Now;

        var cantidad = listaOrdenes.Count;

        var fechaTexto = fechaEjecucion.ToString(
            "dd/MM/yyyy HH:mm:ss"
        );

        var cantidadTexto = cantidad.ToString(
            "N0",
            System.Globalization.CultureInfo.InvariantCulture
        );

        var textoResultado = cantidad > 0
            ? "Con registros"
            : "Sin registros";

        var descripcion = cantidad > 0
            ? $"El proceso automático de cierre de órdenes de venta ha concluido. Se reportan {cantidadTexto} {(cantidad == 1 ? "orden" : "órdenes")} con estado final Cerrado, según la información devuelta por SAP. A continuación, se presenta el detalle para su consulta y trazabilidad."
            : "El proceso automático de cierre de órdenes de venta ha concluido; sin embargo, no se devolvieron órdenes para incluir en este reporte. No hay registros que detallar en esta ejecución.";


        // ==========================================================
        // OBTENER VALORES DEL PROCEDIMIENTO ALMACENADO
        // ==========================================================

        string ObtenerValor(OrdenPendiente orden, string campo)
        {
            if (orden == null || orden.Campos == null)
                return "";

            var dato = orden.Campos.FirstOrDefault(x =>
                string.Equals(
                    x.Key,
                    campo,
                    StringComparison.OrdinalIgnoreCase
                ));

            if (dato.Key == null)
                return "";

            return dato.Value switch
            {
                null => "",

                DateTime fecha => fecha.ToString(
                    "dd/MM/yyyy HH:mm:ss"
                ),

                _ => Convert.ToString(
                    dato.Value,
                    System.Globalization.CultureInfo.InvariantCulture
                ) ?? ""
            };
        }


        // ==========================================================
        // INICIO HTML
        // ==========================================================

        sb.Append($@"
<!DOCTYPE html>
<html lang='es'>

<head>
    <meta charset='utf-8'>
    <meta name='viewport' content='width=device-width, initial-scale=1.0'>

    <title>Notificación de cierre automático</title>
</head>

<body style='
    margin:0;
    padding:0;
    background-color:#f2f5f8;
    font-family:Arial,Helvetica,sans-serif;
    color:#334155;
'>

<table role='presentation'
       width='100%'
       cellpadding='0'
       cellspacing='0'
       border='0'
       style='background-color:#f2f5f8;'>

    <tr>

        <td align='center' style='padding:30px 12px;'>

            <!-- CONTENEDOR PRINCIPAL -->

            <table role='presentation'
                   width='720'
                   cellpadding='0'
                   cellspacing='0'
                   border='0'
                   style='
                       width:100%;
                       max-width:720px;
                       background-color:#ffffff;
                       border:1px solid #e2e8f0;
                       border-radius:10px;
                       overflow:hidden;
                   '>

                <!-- ====================================== -->
                <!-- ENCABEZADO -->
                <!-- ====================================== -->

                <tr>

                    <td style='
                        background-color:#19354f;
                        padding:30px 34px;
                        border-bottom:5px solid #18a88f;
                    '>

                        <p style='
                            margin:0 0 12px;
                            color:#7de0c6;
                            font-size:11px;
                            font-weight:bold;
                            letter-spacing:1.5px;
                        '>
                            NOTIFICACIÓN AUTOMÁTICA
                        </p>

                        <h1 style='
                            margin:0;
                            color:#ffffff;
                            font-size:24px;
                            font-weight:600;
                            line-height:1.4;
                        '>
                            Cierre automático de órdenes de venta
                        </h1>

                        <p style='
                            margin:10px 0 0;
                            color:#d5e3ec;
                            font-size:14px;
                            line-height:1.6;
                        '>
                            Resultado de ejecución y detalle de órdenes
                            reportadas por SAP Business One.
                        </p>

                    </td>

                </tr>


                <!-- ====================================== -->
                <!-- CONTENIDO -->
                <!-- ====================================== -->

                <tr>

                    <td style='padding:30px 34px 15px;'>

                        <p style='
                            margin:0 0 12px;
                            font-size:14px;
                            line-height:1.7;
                            color:#34495e;
                        '>
                            <strong>Estimado usuario:</strong>
                        </p>

                        <p style='
                            margin:0;
                            font-size:14px;
                            line-height:1.8;
                            color:#64748b;
                        '>
                            {descripcion}
                        </p>

                    </td>

                </tr>


                <!-- ====================================== -->
                <!-- RESUMEN DE EJECUCIÓN -->
                <!-- ====================================== -->

                <tr>

                    <td style='padding:15px 34px 25px;'>

                        <h2 style='
                            margin:0 0 15px;
                            color:#263746;
                            font-size:16px;
                            font-weight:600;
                        '>
                            Resumen de ejecución
                        </h2>

                        <table role='presentation'
                               width='100%'
                               cellpadding='0'
                               cellspacing='0'
                               border='0'>

                            <tr>

                                <!-- FECHA -->

                                <td width='34%'
                                    valign='top'
                                    style='padding:5px;'>

                                    <table role='presentation'
                                           width='100%'
                                           cellpadding='0'
                                           cellspacing='0'
                                           border='0'
                                           style='
                                               background-color:#f1f5f9;
                                               border:1px solid #e2e8f0;
                                           '>

                                        <tr>
                                            <td style='padding:14px;'>

                                                <p style='
                                                    margin:0 0 8px;
                                                    color:#64748b;
                                                    font-size:10px;
                                                    font-weight:bold;
                                                    letter-spacing:.5px;
                                                '>
                                                    FECHA DE EJECUCIÓN
                                                </p>

                                                <p style='
                                                    margin:0;
                                                    color:#263746;
                                                    font-size:13px;
                                                    font-weight:bold;
                                                    line-height:1.5;
                                                '>
                                                    {fechaTexto}
                                                </p>

                                            </td>
                                        </tr>

                                    </table>

                                </td>


                                <!-- CANTIDAD -->

                                <td width='33%'
                                    valign='top'
                                    style='padding:5px;'>

                                    <table role='presentation'
                                           width='100%'
                                           cellpadding='0'
                                           cellspacing='0'
                                           border='0'
                                           style='
                                               background-color:#f1f5f9;
                                               border:1px solid #e2e8f0;
                                           '>

                                        <tr>
                                            <td style='padding:14px;'>

                                                <p style='
                                                    margin:0 0 8px;
                                                    color:#64748b;
                                                    font-size:10px;
                                                    font-weight:bold;
                                                    letter-spacing:.5px;
                                                '>
                                                    ÓRDENES INCLUIDAS
                                                </p>

                                                <p style='
                                                    margin:0;
                                                    color:#19354f;
                                                    font-size:24px;
                                                    font-weight:bold;
                                                '>
                                                    {cantidadTexto}
                                                </p>

                                            </td>
                                        </tr>

                                    </table>

                                </td>


                                <!-- RESULTADO -->

                                <td width='33%'
                                    valign='top'
                                    style='padding:5px;'>

                                    <table role='presentation'
                                           width='100%'
                                           cellpadding='0'
                                           cellspacing='0'
                                           border='0'
                                           style='
                                               background-color:#e8f6f0;
                                               border:1px solid #c8e9d9;
                                           '>

                                        <tr>
                                            <td style='padding:14px;'>

                                                <p style='
                                                    margin:0 0 8px;
                                                    color:#16865d;
                                                    font-size:10px;
                                                    font-weight:bold;
                                                    letter-spacing:.5px;
                                                '>
                                                    RESULTADO
                                                </p>

                                                <p style='
                                                    margin:0;
                                                    color:#16865d;
                                                    font-size:15px;
                                                    font-weight:bold;
                                                '>
                                                    {textoResultado}
                                                </p>

                                            </td>
                                        </tr>

                                    </table>

                                </td>

                            </tr>

                        </table>

                    </td>

                </tr>


                <!-- ====================================== -->
                <!-- DETALLE DE ÓRDENES -->
                <!-- ====================================== -->

                <tr>

                    <td style='padding:5px 34px 15px;'>

                        <h2 style='
                            margin:0 0 8px;
                            color:#263746;
                            font-size:16px;
                            font-weight:600;
                        '>
                            Detalle de órdenes reportadas
                        </h2>

                        <p style='
                            margin:0 0 18px;
                            color:#84929a;
                            font-size:12px;
                            line-height:1.6;
                        '>
                            A continuación, se muestra la relación de
                            documentos identificados durante la ejecución
                            del proceso automático.
                        </p>


                        <!-- TABLA -->

                        <table role='presentation'
                               width='100%'
                               cellpadding='0'
                               cellspacing='0'
                               border='0'
                               style='
                                   width:100%;
                                   border-collapse:collapse;
                                   font-size:13px;
                               '>

                            <tr>

                                <th align='left'
                                    width='33%'
                                    style='
                                        padding:13px 12px;
                                        background-color:#1c806f;
                                        color:#ffffff;
                                        border:1px solid #176e60;
                                        font-size:12px;
                                    '>
                                    DocEntry SAP
                                </th>

                                <th align='left'
                                    width='33%'
                                    style='
                                        padding:13px 12px;
                                        background-color:#1c806f;
                                        color:#ffffff;
                                        border:1px solid #176e60;
                                        font-size:12px;
                                    '>
                                    DocNum SAP
                                </th>

                                <th align='left'
                                    width='34%'
                                    style='
                                        padding:13px 12px;
                                        background-color:#1c806f;
                                        color:#ffffff;
                                        border:1px solid #176e60;
                                        font-size:12px;
                                    '>
                                    Estado final
                                </th>

                            </tr>
    ");


        // ==========================================================
        // REGISTROS
        // ==========================================================

        foreach (var orden in listaOrdenes)
        {
            var docEntry = ObtenerValor(orden, "DOCENTRY_SAP");
            var docNum = ObtenerValor(orden, "DOCNUM_SAP");

            sb.Append($@"

                            <tr>

                                <td style='
                                    padding:13px 12px;
                                    border:1px solid #e5ebef;
                                    color:#263746;
                                    font-weight:600;
                                '>
                                    {WebUtility.HtmlEncode(docEntry)}
                                </td>

                                <td style='
                                    padding:13px 12px;
                                    border:1px solid #e5ebef;
                                    color:#263746;
                                    font-weight:600;
                                '>
                                    {WebUtility.HtmlEncode(docNum)}
                                </td>

                                <td style='
                                    padding:13px 12px;
                                    border:1px solid #e5ebef;
                                '>

                                    <span style='
                                        display:inline-block;
                                        padding:5px 11px;
                                        background-color:#e6f7f0;
                                        color:#16865d;
                                        border:1px solid #bce9d7;
                                        border-radius:20px;
                                        font-size:11px;
                                        font-weight:bold;
                                    '>
                                        Cerrado
                                    </span>

                                </td>

                            </tr>

        ");
        }


        // ==========================================================
        // SIN REGISTROS
        // ==========================================================

        if (cantidad == 0)
        {
            sb.Append(@"

                            <tr>

                                <td colspan='3'
                                    align='center'
                                    style='
                                        padding:25px 15px;
                                        border:1px solid #e5ebef;
                                        color:#84929a;
                                        font-size:13px;
                                    '>

                                    No se encontraron órdenes para
                                    incluir en este reporte.

                                </td>

                            </tr>

        ");
        }


        // ==========================================================
        // CIERRE DE TABLA
        // ==========================================================

        sb.Append(@"

                        </table>

                    </td>

                </tr>


                <!-- ====================================== -->
                <!-- INFORMACIÓN ADICIONAL -->
                <!-- ====================================== -->

                <tr>

                    <td style='padding:15px 34px 30px;'>

                        <table role='presentation'
                               width='100%'
                               cellpadding='0'
                               cellspacing='0'
                               border='0'
                               style='
                                   background-color:#f1f5f9;
                                   border-left:4px solid #18a88f;
                               '>

                            <tr>

                                <td style='padding:16px 18px;'>

                                    <p style='
                                        margin:0 0 7px;
                                        color:#263746;
                                        font-size:13px;
                                        font-weight:bold;
                                    '>
                                        Información de trazabilidad
                                    </p>

                                    <p style='
                                        margin:0;
                                        color:#64748b;
                                        font-size:12px;
                                        line-height:1.7;
                                    '>
                                        Los identificadores DocEntry y
                                        DocNum permiten localizar y
                                        verificar cada documento
                                        directamente en SAP Business One.
                                    </p>

                                </td>

                            </tr>

                        </table>

                    </td>

                </tr>


                <!-- ====================================== -->
                <!-- FOOTER -->
                <!-- ====================================== -->

                <tr>

                    <td align='center'
                        style='
                            padding:22px 25px;
                            background-color:#edf2f5;
                            border-top:1px solid #e2e8f0;
                        '>

                        <p style='
                            margin:0 0 7px;
                            color:#526579;
                            font-size:12px;
                            font-weight:bold;
                        '>
                            CIERRE_PEDIDO_AUTOMATICO
                        </p>

                        <p style='
                            margin:0 0 6px;
                            color:#84929a;
                            font-size:11px;
                            line-height:1.6;
                        '>
                            Este reporte ha sido generado automáticamente
                            por el servicio de cierre de órdenes de venta.
                        </p>

                        <p style='
                            margin:0;
                            color:#84929a;
                            font-size:11px;
                        '>
                            Este mensaje es informativo.
                            Por favor, no responda a este correo electrónico.
                        </p>

                    </td>

                </tr>

            </table>

            <!-- FIN CONTENEDOR PRINCIPAL -->

        </td>

    </tr>

</table>

</body>
</html>
    ");

        return sb.ToString();
    }



}
