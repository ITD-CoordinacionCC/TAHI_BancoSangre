using MediatR;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Donadores;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Api.Integracion;

internal static partial class EndpointsPersonal
{
    private static void MapearDonadores(RouteGroupBuilder rutas)
    {
        var donadores = rutas.MapGroup("/donadores");
        donadores.MapPost("", async (RegistrarDonador entrada, ISender sender, CancellationToken token) =>
        {
            var registro = await sender.Send(entrada, token);
            return registro.Estado switch
            {
                EstadoRegistro.Creado => Results.Created($"/api/personal/donadores/{registro.Dato.Uid}/historial", registro.Dato),
                EstadoRegistro.Existente => Results.Ok(registro.Dato),
                _ => Results.Problem(statusCode: 409, title: "La referencia ya está asociada a otro nombre.")
            };
        }).RequireAuthorization(PermisosPersonal.Donadores);

        donadores.MapGet("/{uid:guid}/historial", async (Guid uid, ISender sender, CancellationToken token) =>
        {
            if (uid == Guid.Empty) throw new EntradaInvalida("uid", "Indica un UID de donador válido.");
            var historial = await sender.Send(new ConsultarHistorialDonador(uid), token);
            return historial is null ? Results.NotFound() : Results.Ok(historial);
        }).RequireAuthorization(PermisosPersonal.HistorialDonador);

        donadores.MapPost("/{uid:guid}/evaluaciones", async (Guid uid, EvaluacionEntrada entrada, ISender sender, CancellationToken token) =>
        {
            var evaluacionUid = await sender.Send(new EvaluarDonador(uid, entrada.Decision, entrada.Motivo), token);
            return Results.Created($"/api/personal/donadores/{uid}/historial", new { evaluacionUid });
        }).RequireAuthorization(PermisosPersonal.EvaluacionDonador);

        donadores.MapPost("/{uid:guid}/extracciones", async (Guid uid, ExtraccionEntrada entrada, ISender sender, CancellationToken token) =>
        {
            var extraccionUid = await sender.Send(new RegistrarExtraccion(uid, entrada.EvaluacionUid, entrada.Resultado,
                entrada.Inicio, entrada.Fin, entrada.Incidencia, entrada.Destino), token);
            return Results.Created($"/api/personal/donadores/{uid}/historial", new { extraccionUid });
        }).RequireAuthorization(PermisosPersonal.Donadores);

        rutas.MapGet("/reportes/donadores", async (DateTimeOffset desde, DateTimeOffset hasta, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ConsultarEstadisticasDonadores(desde, hasta), token)))
            .RequireAuthorization(PermisosPersonal.Reportes);
    }

    private static void MapearLaboratorio(RouteGroupBuilder rutas)
    {
        rutas.MapPost("/laboratorio/muestras", async (MuestraPersonalEntrada entrada, ISender sender, CancellationToken token) =>
        {
            if (!Enum.TryParse<OrigenMuestra>(entrada.Origen, true, out var origen)
                || !string.Equals(origen.ToString(), entrada.Origen, StringComparison.OrdinalIgnoreCase))
                throw new EntradaInvalida("origen", "Elige donacion, unidad o solicitud.");
            var origenUid = entrada.OrigenUid;
            if (entrada.Folio is not null)
            {
                var folio = entrada.Folio.Trim();
                if (origen != OrigenMuestra.Solicitud || origenUid != Guid.Empty || !folio.StartsWith("SOL-", StringComparison.OrdinalIgnoreCase)
                    || !Guid.TryParseExact(folio.AsSpan(4), "N", out origenUid) || origenUid == Guid.Empty)
                    throw new EntradaInvalida("folio", "Indica un folio de solicitud válido como origen de la muestra.");
            }
            var uid = await sender.Send(new RegistrarMuestra(entrada.Uid, origen, origenUid, entrada.Tipo, entrada.Fecha), token);
            return Results.Json(new { uid }, statusCode: 201);
        }).RequireAuthorization(PermisosPersonal.LaboratorioClinico);

        rutas.MapPost("/laboratorio/muestras/{uid:guid}/resultados", async (Guid uid, ResultadoPersonalEntrada entrada,
            ISender sender, CancellationToken token) =>
            Results.Json(await sender.Send(new GuardarResultado(uid, entrada.Prueba, entrada.Resultado, entrada.Valor,
                entrada.Final, entrada.SustituyeUid, entrada.Motivo), token), statusCode: 201))
            .RequireAuthorization(PermisosPersonal.LaboratorioClinico);

        rutas.MapPost("/solicitudes/{folio}/unidades/{unidad:guid}/cruce", async (string folio, Guid unidad, CrucePersonalEntrada entrada,
            HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            var actor = PermisosPersonal.Actor(contexto.User)!.Value;
            await sender.Send(new RegistrarCruce(folio, unidad, entrada.UidMuestra, entrada.Compatible, actor.ToString("D")), token);
            return Results.NoContent();
        }).RequireAuthorization(PermisosPersonal.Cruce);
    }

    private sealed record EvaluacionEntrada(string? Decision, string? Motivo);
    private sealed record ExtraccionEntrada(Guid EvaluacionUid, string? Resultado, DateTimeOffset Inicio, DateTimeOffset Fin,
        string? Incidencia, string? Destino);
    private sealed record MuestraPersonalEntrada(Guid Uid, string? Origen, Guid OrigenUid, string? Tipo, DateTimeOffset Fecha, string? Folio);
    private sealed record ResultadoPersonalEntrada(string? Prueba, string? Resultado, string? Valor, bool Final, Guid? SustituyeUid, string? Motivo);
    private sealed record CrucePersonalEntrada(Guid UidMuestra, bool? Compatible);
}
