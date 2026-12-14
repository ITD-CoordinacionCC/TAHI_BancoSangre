using MediatR;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Api.Demostracion;

internal static partial class EndpointsDemostracion
{
    private static void MapearDevoluciones(RouteGroupBuilder demo)
    {
        demo.MapPost("/entregas/{folioEntrega}/unidades/{unidadUid:guid}/destinos", async (
            string folioEntrega, Guid unidadUid, DatosDestino datos, HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            if (ObtenerModulo(contexto) is not { } modulo) return ModuloRequerido();
            var resultado = await sender.Send(new ReportarTransfusion(modulo, folioEntrega, unidadUid,
                datos.IdOperacionOrigen, datos.Destino, datos.InformadoEn), token);
            return resultado.Estado switch
            {
                EstadoRegistro.Creado => Results.Json(new { idRegistro = resultado.Dato }, statusCode: 201),
                EstadoRegistro.Existente => Results.Ok(new { idRegistro = resultado.Dato }),
                _ => Results.Problem(statusCode: 409, title: "El identificador ya se utilizó con otros datos.")
            };
        });
        demo.MapPost("/entregas/{folioEntrega}/unidades/{unidadUid:guid}/devoluciones", async (
            string folioEntrega, Guid unidadUid, DatosDevolucion datos, HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            if (ObtenerModulo(contexto) is not { } modulo) return ModuloRequerido();
            var resultado = await sender.Send(new SolicitarDevolucion(modulo, folioEntrega, unidadUid, datos.IdOperacionOrigen, datos.Motivo), token);
            return resultado.Estado switch
            {
                EstadoRegistro.Creado => Results.Json(new { idRegistro = resultado.Dato }, statusCode: 201),
                EstadoRegistro.Existente => Results.Ok(new { idRegistro = resultado.Dato }),
                _ => Results.Problem(statusCode: 409, title: "El identificador ya se utilizó con otros datos.")
            };
        });
        demo.MapGet("/devoluciones/{uid:guid}", async (Guid uid, HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            if (!EsOperadorBanco(contexto)) return ModuloRequerido();
            var detalle = await sender.Send(new ConsultarDevolucion(uid), token);
            return detalle is null ? Results.NotFound() : Results.Ok(detalle);
        });
        demo.MapPost("/devoluciones/{uid:guid}/recepcion", async (Guid uid, DatosRecepcion datos,
            HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            if (!EsOperadorBanco(contexto)) return ModuloRequerido();
            var nueva = await sender.Send(new RecibirDevolucion(uid, datos.IdOperacion, datos.Condicion), token);
            return Results.Json(new { uid, estado = "recibida_en_revision" }, statusCode: nueva ? 201 : 200);
        });
    }

    private sealed record DatosDevolucion(Guid IdOperacionOrigen, string? Motivo);
    private sealed record DatosDestino(Guid IdOperacionOrigen, string? Destino, DateTimeOffset? InformadoEn);
    private sealed record DatosRecepcion(Guid IdOperacion, string? Condicion);
}
