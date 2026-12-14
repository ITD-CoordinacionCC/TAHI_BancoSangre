using MediatR;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Api.Demostracion;

internal static partial class EndpointsDemostracion
{
    private static void MapearRecepciones(RouteGroupBuilder demo)
    {
        demo.MapPost("/entregas/{folioEntrega}/unidades/{unidadUid:guid}/recepcion", async (
            string folioEntrega, Guid unidadUid, DatosRecepcionEntrega entrada,
            HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            if (ObtenerModulo(contexto) is not { } modulo)
                return ModuloRequerido();

            var registro = await sender.Send(new ConfirmarRecepcion(modulo, folioEntrega, unidadUid,
                entrada.IdOperacionOrigen, entrada.Resultado, entrada.Notas), token);
            return Results.Json(new { registro.RecepcionUid }, statusCode: registro.Creada ? 201 : 200);
        });
    }

    private sealed record DatosRecepcionEntrega(Guid IdOperacionOrigen, string? Resultado, string? Notas);
}
