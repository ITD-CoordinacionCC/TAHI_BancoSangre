using MediatR;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Api.Demostracion;

internal static partial class EndpointsDemostracion
{
    private static void MapearHemovigilancia(RouteGroupBuilder demo)
    {
        var reportes = demo.MapGroup("/hemovigilancia/reportes");
        reportes.MapPost("", async (ReporteEntrada entrada, HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            if (ObtenerModulo(contexto) is not { } modulo)
                return ModuloRequerido();
            var resultado = await sender.Send(new ReportarEventoAdverso(modulo, entrada.OrigenUid,
                entrada.SolicitudUid, entrada.PacienteUid, entrada.Tipo, entrada.Descripcion, entrada.Unidades,
                entrada.FolioEntrega, entrada.FolioSolicitud), token);
            var cuerpo = new { Uid = resultado.Dato };
            return resultado.Estado switch
            {
                EstadoRegistro.Creado => Results.Json(cuerpo, statusCode: 201),
                EstadoRegistro.Existente => Results.Ok(cuerpo),
                _ => Results.Problem(statusCode: 409, title: "Ese UID de origen ya se usó con otros datos.")
            };
        });
        reportes.MapPost("/{uid:guid}/seguimientos", async (Guid uid, SeguimientoEntrada entrada,
            HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            if (!EsOperadorBanco(contexto))
                return ModuloRequerido();
            var seguimiento = await sender.Send(new RegistrarSeguimientoAdverso(uid, entrada.Hallazgos,
                entrada.Acciones, entrada.Pendiente, entrada.Unidades), token);
            return Results.Json(new { Uid = seguimiento }, statusCode: 201);
        });
        reportes.MapPost("/{uid:guid}/cierre", async (Guid uid, CierreEntrada entrada,
            HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            if (!EsOperadorBanco(contexto))
                return ModuloRequerido();
            await sender.Send(new CerrarEventoAdverso(uid, entrada.Resolucion), token);
            return Results.NoContent();
        });
    }

    private static bool EsOperadorBanco(HttpContext contexto) =>
        contexto.Request.Headers["X-Servicio-Simulado"].ToString() == "banco-sangre";

    private sealed record ReporteEntrada(Guid OrigenUid, Guid? SolicitudUid, Guid? PacienteUid,
        string? Tipo, string? Descripcion, Guid[]? Unidades, string? FolioEntrega, string? FolioSolicitud);
    private sealed record SeguimientoEntrada(string? Hallazgos, string? Acciones, bool Pendiente, Guid[]? Unidades);
    private sealed record CierreEntrada(string? Resolucion);
}
