using System.Data.Common;
using MediatR;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Almacen;
using TAHI_BancoSangre.Aplicacion.Inventario;
using TAHI_BancoSangre.Aplicacion.Solicitudes;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Api.Integracion;

internal static partial class EndpointsPersonal
{
    internal static void MapearOperacionesPersonal(this WebApplication app, bool almacen, string? protocoloDevolucion = null, bool liberacionUrgente = false, bool revisionLiberacion = false)
    {
        var rutas = app.MapGroup("/api/personal").RequireAuthorization(SesionPersonalSeg.Cookie)
            .RequireRateLimiting(SesionPersonalSeg.Limite);
        rutas.WithMetadata(new RequestSizeLimitAttribute(65536));
        rutas.AddEndpointFilter(async (contexto, siguiente) =>
        {
            var http = contexto.HttpContext;
            http.Response.Headers.CacheControl = "no-store";
            var ruta = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
            var actor = PermisosPersonal.Actor(http.User);
            IResult? error = null;
            try
            {
                if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method))
                    await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http);
                var respuesta = await siguiente(contexto);
                app.Logger.LogInformation("Operación de personal {Ruta} por {Actor} respondió {Estado}; correlación {Correlacion}.",
                    ruta, actor, (respuesta as IStatusCodeHttpResult)?.StatusCode ?? 200, http.TraceIdentifier);
                return respuesta;
            }
            catch (AntiforgeryValidationException)
            {
                error = Results.Problem(statusCode: 400, title: "No se pudo validar el token CSRF.");
            }
            catch (EntradaInvalida datos)
            {
                error = Results.ValidationProblem(new Dictionary<string, string[]> { [datos.Campo] = [datos.Message] });
            }
            catch (RecursoNoEncontrado)
            {
                error = Results.Problem(statusCode: 404, title: "Recurso no encontrado.");
            }
            catch (ConflictoSuministro conflicto)
            {
                error = Results.Problem(statusCode: 409, title: conflicto.Message);
            }
            catch (DbException datos)
            {
                app.Logger.LogError("Error de persistencia {Codigo} en {Ruta}; correlación {Correlacion}.", datos.ErrorCode, ruta, http.TraceIdentifier);
                error = Results.Problem(statusCode: 503, title: "La base de datos no está disponible.");
            }

            app.Logger.LogInformation("Operación de personal {Ruta} por {Actor} respondió {Estado}; correlación {Correlacion}.",
                ruta, actor, (error as IStatusCodeHttpResult)?.StatusCode, http.TraceIdentifier);
            return error;
        });

        rutas.MapGet("/inventario", async (string? componente, string? estado, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ConsultarInventario(componente, estado), token))).RequireAuthorization(PermisosPersonal.Consulta);
        rutas.MapGet("/inventario/alertas-caducidad", async (int? horas, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ConsultarAlertasCaducidad(horas ?? 24), token))).RequireAuthorization(PermisosPersonal.Consulta);
        rutas.MapGet("/refrigeracion/equipos/{uid:guid}", async (Guid uid, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ConsultarEquipoRefrigeracion(uid), token))).RequireAuthorization(PermisosPersonal.Consulta);
        rutas.MapGet("/refrigeracion/equipos/{uid:guid}/temperatura", async (Guid uid, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ConsultarTemperatura(uid), token))).RequireAuthorization(PermisosPersonal.Consulta);
        rutas.MapGet("/inventario/unidades/{uid:guid}/trazabilidad", async (Guid uid, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ConsultarTrazabilidadUnidad(uid), token))).RequireAuthorization(PermisosPersonal.Trazabilidad);
        rutas.MapGet("/solicitudes/pendientes", async (ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ConsultarColaSolicitudes(), token))).RequireAuthorization(PermisosPersonal.Trazabilidad);

        rutas.MapPost("/solicitudes/{folio}/revision", async
            (string folio, RevisionEntrada entrada, ISender sender, CancellationToken token) =>
        {
            await sender.Send(new RevisarSolicitud(folio, entrada.OperacionUid, entrada.Decision, entrada.Prioridad, entrada.TriageUid, entrada.Motivo), token);
            return Results.NoContent();
        }).RequireAuthorization(PermisosPersonal.Revision);
        rutas.MapPost("/inventario/incidencias-conservacion/{incidencia:guid}/unidades/{unidad:guid}/resolucion", async
            (Guid incidencia, Guid unidad, DisposicionEntrada entrada, ISender sender, CancellationToken token) =>
        {
            await sender.Send(new ResolverIncidenciaConservacion(incidencia, unidad, entrada.OperacionUid, entrada.Disposicion, entrada.Evidencia), token);
            return Results.NoContent();
        }).RequireAuthorization(PermisosPersonal.Revision);

        rutas.MapPost("/inventario/unidades/{uid:guid}/traslados", async
            (Guid uid, TrasladoEntrada entrada, ISender sender, CancellationToken token) =>
        {
            await sender.Send(new TrasladarUnidad(uid, entrada.OrigenUid, entrada.DestinoUid, entrada.OperacionUid, entrada.Motivo), token);
            return Results.NoContent();
        }).RequireAuthorization(PermisosPersonal.Inventario);
        rutas.MapPost("/inventario/ubicaciones/{uid:guid}/conciliaciones", async
            (Guid uid, ConciliacionEntrada entrada, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ConciliarInventario(uid, entrada.OperacionUid, entrada.UnidadesObservadas, entrada.Motivo), token)))
            .RequireAuthorization(PermisosPersonal.Inventario);
        rutas.MapPost("/inventario/unidades/{uid:guid}/baja", async
            (Guid uid, BajaEntrada entrada, ISender sender, CancellationToken token) =>
        {
            await sender.Send(new DarBajaUnidad(uid, entrada.OperacionUid, entrada.Motivo, entrada.Destino), token);
            return Results.NoContent();
        }).RequireAuthorization(PermisosPersonal.Inventario);
        rutas.MapPost("/refrigeracion/equipos/{uid:guid}/lecturas", async
            (Guid uid, LecturaEntrada entrada, ISender sender, CancellationToken token) =>
        {
            await sender.Send(new RegistrarLecturaTemperatura(uid, entrada.EventoUid, entrada.MedidaUtc, entrada.Celsius, entrada.Origen), token);
            return Results.NoContent();
        }).RequireAuthorization(PermisosPersonal.Inventario);
        rutas.MapPost("/inventario/incidencias-conservacion", async
            (RegistrarIncidenciaConservacion entrada, ISender sender, CancellationToken token) =>
        {
            await sender.Send(entrada, token);
            return Results.NoContent();
        }).RequireAuthorization(PermisosPersonal.Inventario);
        rutas.MapPost("/inventario/incidencias-conservacion/{uid:guid}/confirmacion-respaldo", async
            (Guid uid, RespaldoEntrada entrada, ISender sender, CancellationToken token) =>
        {
            await sender.Send(new ConfirmarRespaldoRefrigeracion(uid, entrada.OperacionUid, entrada.Resultado, entrada.EquipoRecuperado, entrada.Evidencia), token);
            return Results.NoContent();
        }).RequireAuthorization(PermisosPersonal.Inventario);

        rutas.MapPost("/solicitudes/{folio}/reservas/{unidad:guid}", async (string folio, Guid unidad, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ReservarUnidad(folio, unidad), token))).RequireAuthorization(PermisosPersonal.Despacho);
        rutas.MapDelete("/solicitudes/{folio}/reservas/{unidad:guid}", async (string folio, Guid unidad, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new CerrarReservaUnidad(folio, unidad), token))).RequireAuthorization(PermisosPersonal.Despacho);
        rutas.MapPost("/solicitudes/{folio}/entregas", async
            (string folio, EntregaEntrada entrada, ISender sender, CancellationToken token) =>
        {
            var registro = await sender.Send(new RegistrarEntrega(folio, entrada.UidOperacionOrigen, entrada.Unidades), token);
            return registro.Estado switch
            {
                EstadoRegistro.Creado => Results.Json(registro.Dato, statusCode: 201),
                EstadoRegistro.Existente => Results.Ok(registro.Dato),
                _ => Results.Problem(statusCode: 409, title: "El UID ya se usó con otra entrega.")
            };
        }).RequireAuthorization(PermisosPersonal.Despacho);

        rutas.MapGet("/reportes/consumo", async (DateTimeOffset desde, DateTimeOffset hasta, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ConsultarConsumo(desde, hasta), token))).RequireAuthorization(PermisosPersonal.Reportes);
        rutas.MapGet("/reportes/demanda", async (DateTimeOffset desde, DateTimeOffset hasta, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ConsultarDemanda(desde, hasta), token))).RequireAuthorization(PermisosPersonal.Reportes);

        MapearDonadores(rutas);
        MapearLaboratorio(rutas);
        MapearDevolucionesYHemovigilancia(rutas, protocoloDevolucion);
        if (liberacionUrgente) MapearLiberacionUrgente(rutas);
        MapearProcesamiento(rutas, revisionLiberacion);
        if (almacen) MapearAlmacen(rutas);
    }

    private static void MapearAlmacen(RouteGroupBuilder rutas)
    {
        rutas.MapGet("/almacen/insumos/{clave}", async (string clave, ISender sender, CancellationToken token) =>
        {
            var resultado = await sender.Send(new ConsultarInsumo(clave), token);
            return resultado.Estado switch
            {
                EstadoConsultaInsumo.Confirmada => Results.Ok(resultado),
                EstadoConsultaInsumo.SinCoincidencias => Results.Ok(new { estado = "sinCoincidencias" }),
                EstadoConsultaInsumo.NoEncontrada => Results.Problem(statusCode: 404, title: "Insumo no encontrado."),
                EstadoConsultaInsumo.SinAcceso => Results.Problem(statusCode: 502, title: "Almacén denegó la consulta."),
                _ => Results.Problem(statusCode: 503, title: "Almacén no está disponible.")
            };
        }).RequireAuthorization(PermisosPersonal.ConsultarAlmacen);
        rutas.MapPut("/almacen/borradores/{uid:guid}", async
            (Guid uid, BorradorEntrada entrada, ISender sender, CancellationToken token) =>
            Results.Ok(new { borradorId = await sender.Send(new GuardarBorradorRequisicion(uid, entrada.AreaSolicitanteId,
                entrada.Prioridad, entrada.Partidas), token) })).RequireAuthorization(PermisosPersonal.PrepararRequisicion);
        rutas.MapPost("/almacen/borradores/{uid:guid}/confirmacion", async (Guid uid, ISender sender, CancellationToken token) =>
        {
            var acuse = await sender.Send(new ConfirmarRequisicion(uid), token);
            return Results.Json(acuse, statusCode: acuse.Estado switch
            {
                EstadoRequisicion.Registrada => 200,
                EstadoRequisicion.RequiereRevision => 409,
                _ => 202
            });
        }).RequireAuthorization(PermisosPersonal.ConfirmarRequisicion);
    }

    private sealed record RevisionEntrada(Guid OperacionUid, string? Decision, string? Prioridad, Guid? TriageUid, string? Motivo);
    private sealed record DisposicionEntrada(Guid OperacionUid, string? Disposicion, string? Evidencia);
    private sealed record TrasladoEntrada(Guid OrigenUid, Guid DestinoUid, Guid OperacionUid, string? Motivo);
    private sealed record ConciliacionEntrada(Guid OperacionUid, Guid[]? UnidadesObservadas, string? Motivo);
    private sealed record BajaEntrada(Guid OperacionUid, string? Motivo, string? Destino);
    private sealed record LecturaEntrada(Guid EventoUid, DateTimeOffset MedidaUtc, decimal Celsius, string? Origen);
    private sealed record RespaldoEntrada(Guid OperacionUid, string? Resultado, bool? EquipoRecuperado, string? Evidencia);
    private sealed record EntregaEntrada(Guid UidOperacionOrigen, Guid[]? Unidades);
    private sealed record BorradorEntrada(Guid AreaSolicitanteId, string? Prioridad, IReadOnlyList<PartidaRequisicion>? Partidas);
}
