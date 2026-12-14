using MediatR;
using TAHI_BancoSangre.Aplicacion.Almacen;
using TAHI_BancoSangre.Aplicacion.Inventario;
using TAHI_BancoSangre.Aplicacion.Solicitudes;

namespace TAHI_BancoSangre.Api.Demostracion;

internal static partial class EndpointsDemostracion
{
    private static void MapearControlOperativo(RouteGroupBuilder demo, bool almacenHabilitado)
    {
        var operaciones = demo.MapGroup("");
        operaciones.AddEndpointFilter((contexto, siguiente) =>
            contexto.HttpContext.Request.Headers["X-Servicio-Simulado"].ToString() == "banco-sangre"
                ? siguiente(contexto)
                : ValueTask.FromResult<object?>(Results.Problem(statusCode: 403, title: "Operación reservada a Banco de Sangre.")));

        operaciones.MapPost("/inventario/unidades/{uid:guid}/traslados", async
            (Guid uid, TrasladoEntrada datos, ISender sender, CancellationToken token) =>
        {
            await sender.Send(new TrasladarUnidad(uid, datos.OrigenUid, datos.DestinoUid, datos.OperacionUid, datos.Motivo), token);
            return Results.NoContent();
        });
        operaciones.MapPost("/inventario/unidades/{uid:guid}/baja", async
            (Guid uid, BajaEntrada datos, ISender sender, CancellationToken token) =>
        {
            await sender.Send(new DarBajaUnidad(uid, datos.OperacionUid, datos.Motivo, datos.Destino), token);
            return Results.NoContent();
        });
        operaciones.MapPost("/inventario/ubicaciones/{uid:guid}/conciliaciones", async
            (Guid uid, ConciliacionEntrada datos, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ConciliarInventario(uid, datos.OperacionUid, datos.UnidadesObservadas, datos.Motivo), token)));
        operaciones.MapGet("/inventario/alertas-caducidad", async (int? horas, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ConsultarAlertasCaducidad(horas ?? 24), token)));
        operaciones.MapGet("/inventario/unidades/{uid:guid}/trazabilidad", async (Guid uid, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ConsultarTrazabilidadUnidad(uid), token)));

        operaciones.MapPost("/refrigeracion/equipos/{uid:guid}/lecturas", async
            (Guid uid, LecturaEntrada datos, ISender sender, CancellationToken token) =>
        {
            await sender.Send(new RegistrarLecturaTemperatura(uid, datos.EventoUid, datos.MedidaUtc, datos.Celsius, datos.Origen), token);
            return Results.NoContent();
        });
        operaciones.MapGet("/refrigeracion/equipos/{uid:guid}/temperatura", async (Guid uid, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ConsultarTemperatura(uid), token)));
        operaciones.MapGet("/refrigeracion/equipos/{uid:guid}", async (Guid uid, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ConsultarEquipoRefrigeracion(uid), token)));
        operaciones.MapPost("/inventario/incidencias-conservacion/{uid:guid}/unidades/{unidad:guid}/resolucion", async
            (Guid uid, Guid unidad, DisposicionEntrada datos, ISender sender, CancellationToken token) =>
        {
            await sender.Send(new ResolverIncidenciaConservacion(uid, unidad, datos.OperacionUid, datos.Disposicion, datos.Evidencia), token);
            return Results.NoContent();
        });
        operaciones.MapPost("/inventario/incidencias-conservacion/{uid:guid}/confirmacion-respaldo", async
            (Guid uid, RespaldoEntrada datos, ISender sender, CancellationToken token) =>
        {
            await sender.Send(new ConfirmarRespaldoRefrigeracion(uid, datos.OperacionUid, datos.Resultado, datos.EquipoRecuperado, datos.Evidencia), token);
            return Results.NoContent();
        });
        operaciones.MapPost("/solicitudes/{folio}/revision", async
            (string folio, RevisionEntrada datos, ISender sender, CancellationToken token) =>
        {
            await sender.Send(new RevisarSolicitud(folio, datos.OperacionUid, datos.Decision, datos.Prioridad, datos.TriageUid, datos.Motivo), token);
            return Results.NoContent();
        });

        demo.MapPatch("/solicitudes/{folio}", async
            (string folio, ModificacionEntrada datos, HttpContext contexto, ISender sender, CancellationToken token) =>
            ObtenerModulo(contexto) is { } modulo
                ? Results.Ok(await sender.Send(new ModificarSolicitud(modulo, folio, datos.OperacionUid, datos.Cantidad, datos.Prioridad, datos.Motivo), token))
                : ModuloRequerido());

        if (almacenHabilitado)
        {
            operaciones.MapGet("/almacen/insumos/{clave}", async (string clave, ISender sender, CancellationToken token) =>
            {
                var resultado = await sender.Send(new ConsultarInsumo(clave), token);
                return resultado.Estado switch
                {
                    EstadoConsultaInsumo.Confirmada => Results.Ok(resultado),
                    EstadoConsultaInsumo.SinCoincidencias => Results.Ok(new { estado = "sinCoincidencias" }),
                    EstadoConsultaInsumo.NoEncontrada => Results.Problem(statusCode: 404, title: "Insumo no encontrado en Almacén."),
                    EstadoConsultaInsumo.SinAcceso => Results.Problem(statusCode: 502, title: "Almacén no autorizó la consulta del servicio."),
                    _ => Results.Problem(statusCode: 503, title: "Almacén no está disponible.")
                };
            });
            operaciones.MapPost("/almacen/borradores/{uid:guid}/confirmacion", async
                (Guid uid, ISender sender, CancellationToken token) =>
            {
                var acuse = await sender.Send(new ConfirmarRequisicion(uid), token);
                return Results.Json(acuse, statusCode: acuse.Estado switch
                {
                    EstadoRequisicion.Registrada => 200,
                    EstadoRequisicion.RequiereRevision => 409,
                    _ => 202
                });
            });
        }
    }

    private sealed record TrasladoEntrada(Guid OrigenUid, Guid DestinoUid, Guid OperacionUid, string? Motivo);
    private sealed record BajaEntrada(Guid OperacionUid, string? Motivo, string? Destino);
    private sealed record ConciliacionEntrada(Guid OperacionUid, Guid[]? UnidadesObservadas, string? Motivo);
    private sealed record LecturaEntrada(Guid EventoUid, DateTimeOffset MedidaUtc, decimal Celsius, string? Origen);
    private sealed record DisposicionEntrada(Guid OperacionUid, string? Disposicion, string? Evidencia);
    private sealed record RespaldoEntrada(Guid OperacionUid, string? Resultado, bool? EquipoRecuperado, string? Evidencia);
    private sealed record RevisionEntrada(Guid OperacionUid, string? Decision, string? Prioridad, Guid? TriageUid, string? Motivo);
    private sealed record ModificacionEntrada(Guid OperacionUid, int Cantidad, string? Prioridad, string? Motivo);
}
