using MediatR;
using TAHI_BancoSangre.Aplicacion.Inventario;

namespace TAHI_BancoSangre.Api.Demostracion;

internal static partial class EndpointsDemostracion
{
    private static void MapearProcesamiento(RouteGroupBuilder demo)
    {
        var unidades = demo.MapGroup("/inventario/unidades/{uid:guid}");
        unidades.MapPost("/componentes", async (Guid uid, ProcesamientoEntrada entrada,
            HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            if (!EsOperadorBanco(contexto))
                return ModuloRequerido();
            var nuevo = await sender.Send(new ProcesarComponente(uid, entrada.Numero, entrada.Componente,
                entrada.Variante, entrada.VersionPolitica, entrada.UbicacionUid, entrada.Caducidad), token);
            return Results.Json(new { Uid = nuevo }, statusCode: 201);
        });
        unidades.MapPost("/bloqueos", async (Guid uid, BloqueoEntrada entrada,
            HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            if (!EsOperadorBanco(contexto))
                return ModuloRequerido();
            var afectadas = await sender.Send(new BloquearComponente(uid, entrada.Codigo, entrada.Motivo), token);
            return Results.Ok(new { SolicitudesAfectadas = afectadas });
        });
        unidades.MapPost("/liberacion", async (Guid uid, LiberacionEntrada entrada,
            HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            if (!EsOperadorBanco(contexto))
                return ModuloRequerido();
            await sender.Send(new LiberarComponente(uid, entrada.RevisionUid), token);
            return Results.NoContent();
        });
    }

    private sealed record ProcesamientoEntrada(string? Numero, string? Componente, string? Variante,
        string? VersionPolitica, Guid UbicacionUid, DateTimeOffset Caducidad);
    private sealed record BloqueoEntrada(string? Codigo, string? Motivo);
    private sealed record LiberacionEntrada(Guid RevisionUid);
}
