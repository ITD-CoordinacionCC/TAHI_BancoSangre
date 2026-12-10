using MediatR;
using TAHI_BancoSangre.Aplicacion.Solicitudes;

namespace TAHI_BancoSangre.Api.Demostracion;

internal static partial class EndpointsDemostracion
{
    private static void MapearCancelacion(RouteGroupBuilder demo)
    {
        demo.MapPost("/solicitudes/{folio}/cancelacion", async (string folio, DatosCancelacion datos,
            HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            if (ObtenerModulo(contexto) is not { } modulo) return ModuloRequerido();
            return Results.Ok(await sender.Send(new CancelarSolicitud(modulo, folio, datos.UidCancelacionOrigen, datos.Motivo), token));
        });
    }

    private sealed record DatosCancelacion(Guid UidCancelacionOrigen, string? Motivo);
}
