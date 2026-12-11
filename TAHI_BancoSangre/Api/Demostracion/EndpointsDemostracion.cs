using System.Net;
using System.Data.Common;
using MediatR;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Almacen;
using TAHI_BancoSangre.Aplicacion.Donadores;
using TAHI_BancoSangre.Aplicacion.Inventario;
using TAHI_BancoSangre.Aplicacion.Solicitudes;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Api.Demostracion;

internal static partial class EndpointsDemostracion
{
    private const string RutaBase = "/api/demo";
    internal const string PoliticaLimite = "demostracion";

    public static void MapearCasosDemostracion(this WebApplication app, bool sqlHabilitado, bool operacionesClinicasDemo,
        bool almacenHabilitado)
    {
        app.UseWhen(context => context.Request.Path.StartsWithSegments(RutaBase), branch =>
            branch.Use(next => context =>
            {
                var ip = context.Connection.RemoteIpAddress;
                if (ip is not null && IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip))
                {
                    return next(context);
                }

                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            }));

        var demo = app.MapGroup(RutaBase).RequireRateLimiting(PoliticaLimite);
        demo.AddEndpointFilter(async (context, next) =>
        {
            try
            {
                return await next(context);
            }
            catch (EntradaInvalida error)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { [error.Campo] = [error.Message] });
            }
            catch (RecursoNoEncontrado error)
            {
                return Results.Problem(statusCode: 404, title: error.Message);
            }
            catch (ConflictoSuministro error)
            {
                return Results.Problem(statusCode: 409, title: error.Message);
            }
            catch (DbException error)
            {
                app.Logger.LogError("Error SQL {Codigo} en {Operacion}.", error is Microsoft.Data.SqlClient.SqlException sql ? sql.Number : error.ErrorCode,
                    context.HttpContext.GetEndpoint()?.DisplayName);
                return Results.Problem(statusCode: 503, title: "No se pudo completar la operación en la base de datos.");
            }
        });

        demo.MapPost("/donadores", async (RegistrarDonador entrada, ISender sender, CancellationToken token) =>
        {
            var resultado = await sender.Send(entrada, token);
            return resultado.Estado switch
            {
                EstadoRegistro.Creado => Results.Created($"{RutaBase}/donadores/{resultado.Dato.Uid}/historial", resultado.Dato),
                EstadoRegistro.Existente => Results.Ok(resultado.Dato),
                _ => Results.Problem(statusCode: 409, title: "La referencia ya está asociada a otro nombre.")
            };
        });

        demo.MapGet("/donadores/{uid:guid}/historial", async (Guid uid, ISender sender, CancellationToken token) =>
        {
            var historial = await sender.Send(new ConsultarHistorialDonador(uid), token);
            return historial is null ? Results.NotFound() : Results.Ok(historial);
        });

        if (sqlHabilitado)
        {
            demo.MapPut("/almacen/borradores/{uid:guid}", async (Guid uid, BorradorAlmacenEntrada entrada,
                HttpContext contexto, ISender sender, CancellationToken token) =>
            {
                if (!EsOperadorBanco(contexto)) return ModuloRequerido();
                var guardado = await sender.Send(new GuardarBorradorRequisicion(uid, entrada.AreaSolicitanteId,
                    entrada.Prioridad, entrada.Partidas), token);
                return Results.Ok(new { BorradorId = guardado, Estado = "borrador" });
            });
            MapearCancelacion(demo);
            MapearControlOperativo(demo, almacenHabilitado);
            MapearDevoluciones(demo);
            if (operacionesClinicasDemo) MapearOperacionesClinicasDemo(demo);
            MapearRecepciones(demo);
            demo.MapGet("/solicitudes/pendientes", async (HttpContext contexto, ISender sender, CancellationToken token) =>
                EsOperadorBanco(contexto)
                    ? Results.Ok(await sender.Send(new ConsultarColaSolicitudes(), token))
                    : ModuloRequerido());
            demo.MapGet("/consumo", async (DateTimeOffset desde, DateTimeOffset hasta, HttpContext contexto,
                ISender sender, CancellationToken token) => EsOperadorBanco(contexto)
                    ? Results.Ok(await sender.Send(new ConsultarConsumo(desde, hasta), token))
                    : ModuloRequerido());
            MapearHemovigilancia(demo);
            MapearProcesamiento(demo);
            demo.MapGet("/inventario/demanda", async (DateTimeOffset desde, DateTimeOffset hasta,
                HttpContext contexto, ISender sender, CancellationToken token) => EsOperadorBanco(contexto)
                    ? Results.Ok(await sender.Send(new ConsultarDemanda(desde, hasta), token))
                    : ModuloRequerido());
            demo.MapPost("/inventario/incidencias-conservacion", async (RegistrarIncidenciaConservacion entrada,
                HttpContext contexto, ISender sender, CancellationToken token) =>
            {
                if (!EsOperadorBanco(contexto)) return ModuloRequerido();
                await sender.Send(entrada, token);
                return Results.Ok(new { entrada.Uid, Estado = "EN_REVISION" });
            });
            demo.MapPost("/inventario/incidencias-conservacion/{uid:guid}/contingencia", async (Guid uid,
                ContingenciaEntrada entrada, HttpContext contexto, ISender sender, CancellationToken token) =>
            {
                if (!EsOperadorBanco(contexto)) return ModuloRequerido();
                await sender.Send(new RegistrarObservacionContingencia(uid, entrada.OperacionUid,
                    entrada.EstadoRespaldo, entrada.EquipoRecuperado, entrada.Notas), token);
                return Results.Ok(new { entrada.OperacionUid });
            });
            demo.MapGet("/inventario/incidencias-conservacion/{uid:guid}", async (Guid uid,
                HttpContext contexto, ISender sender, CancellationToken token) =>
            {
                if (!EsOperadorBanco(contexto)) return ModuloRequerido();
                var detalle = await sender.Send(new ConsultarIncidenciaConservacion(uid), token);
                return detalle is null ? Results.NotFound() : Results.Ok(detalle);
            });
            demo.MapPost("/laboratorio/muestras", async (
                MuestraEntrada entrada, HttpContext contexto, ISender sender, CancellationToken token) =>
            {
                if (!EsOperadorBanco(contexto))
                    return ModuloRequerido();
                if (!Enum.TryParse<OrigenMuestra>(entrada.Origen, true, out var origen)
                    || !string.Equals(origen.ToString(), entrada.Origen, StringComparison.OrdinalIgnoreCase))
                    throw new EntradaInvalida("origen", "Elige donacion, unidad o solicitud.");
                var uid = await sender.Send(new RegistrarMuestra(entrada.Uid, origen, entrada.OrigenUid,
                    entrada.Tipo, entrada.Fecha), token);
                return Results.Json(new { Uid = uid }, statusCode: 201);
            });

            demo.MapPost("/laboratorio/muestras/{uid:guid}/resultados", async (
                Guid uid, AnalisisEntrada entrada, HttpContext contexto, ISender sender, CancellationToken token) =>
            {
                if (!EsOperadorBanco(contexto))
                    return ModuloRequerido();
                var resultado = await sender.Send(new GuardarResultado(uid, entrada.Prueba, entrada.Resultado,
                    entrada.Valor, entrada.Final, entrada.SustituyeUid, entrada.Motivo), token);
                return Results.Json(resultado, statusCode: 201);
            });

            demo.MapPost("/donadores/{uid:guid}/evaluaciones", async (
                Guid uid, DatosEvaluacion entrada, ISender sender, CancellationToken token) =>
            {
                var evaluacionUid = await sender.Send(new EvaluarDonador(uid, entrada.Decision, entrada.Motivo), token);
                return Results.Created($"{RutaBase}/donadores/{uid}/historial", new { EvaluacionUid = evaluacionUid });
            });

            demo.MapPost("/donadores/{uid:guid}/extracciones", async (
                Guid uid, DatosExtraccion entrada, ISender sender, CancellationToken token) =>
            {
                var extraccionUid = await sender.Send(new RegistrarExtraccion(uid, entrada.EvaluacionUid,
                    entrada.Resultado, entrada.Inicio, entrada.Fin, entrada.Incidencia, entrada.Destino), token);
                return Results.Created($"{RutaBase}/donadores/{uid}/historial", new { ExtraccionUid = extraccionUid });
            });

            demo.MapGet("/donadores/estadisticas", async (
                DateTimeOffset desde, DateTimeOffset hasta, ISender sender, CancellationToken token) =>
                Results.Ok(await sender.Send(new ConsultarEstadisticasDonadores(desde, hasta), token)));
        }

        demo.MapGet("/inventario", async (string? componente, string? estado, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ConsultarInventario(componente, estado), token)));

        if (sqlHabilitado)
        {
            demo.MapPost("/inventario/ingresos", async (IngresarUnidadSql entrada, HttpContext contexto,
                ISender sender, CancellationToken token) =>
            {
                if (!EsOperadorBanco(contexto))
                    return ModuloRequerido();
                var unidad = await sender.Send(entrada, token);
                return Results.Created($"{RutaBase}/inventario", unidad);
            });
        }
        else
        {
            demo.MapPost("/inventario/ingresos", async (RegistrarIngreso entrada, ISender sender, CancellationToken token) =>
            {
                var unidad = await sender.Send(entrada, token);
                return unidad is null
                    ? Results.Problem(statusCode: 409, title: "El UID de la unidad ya está registrado.")
                    : Results.Created($"{RutaBase}/inventario", unidad);
            });
        }

        demo.MapPost("/solicitudes", async (NuevaSolicitud entrada, HttpContext context, ISender sender, CancellationToken token) =>
        {
            if (ObtenerModulo(context) is not { } modulo)
            {
                return ModuloRequerido();
            }

            var resultado = await sender.Send(new RecibirSolicitud(modulo, entrada), token);
            return AcusarSolicitud(resultado);
        });

        demo.MapGet("/solicitudes/{folio}", async (string folio, HttpContext context, ISender sender, CancellationToken token) =>
        {
            if (ObtenerModulo(context) is not { } modulo)
            {
                return ModuloRequerido();
            }

            var solicitud = await sender.Send(new ConsultarSolicitud(modulo, folio), token);
            return solicitud is null ? Results.NotFound() : Results.Ok(solicitud);
        });

        demo.MapGet("/solicitudes/{folio}/entregas", async (string folio, HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            if (ObtenerModulo(contexto) is not { } modulo) return ModuloRequerido();
            var entregas = await sender.Send(new ConsultarEntregasSolicitud(modulo, folio), token);
            return entregas is null ? Results.NotFound() : Results.Ok(entregas);
        });

        MapearSuministro(demo);
    }

    private sealed record DatosEvaluacion(string? Decision, string? Motivo);
    private sealed record MuestraEntrada(Guid Uid, string? Origen, Guid OrigenUid, string? Tipo, DateTimeOffset Fecha);
    private sealed record AnalisisEntrada(string? Prueba, string? Resultado, string? Valor, bool Final,
        Guid? SustituyeUid, string? Motivo);
    private sealed record DatosExtraccion(Guid EvaluacionUid, string? Resultado, DateTimeOffset Inicio,
        DateTimeOffset Fin, string? Incidencia, string? Destino);

    private static IResult AcusarSolicitud(Registro<EstadoSolicitud> resultado)
    {
        var solicitud = resultado.Dato;
        object acuse = solicitud.FolioOriginal is null
            ? new { solicitud.Folio, Estado = "recibida" }
            : new { solicitud.Folio, solicitud.FolioOriginal, Estado = "recibida" };
        return resultado.Estado switch
        {
            EstadoRegistro.Creado => Results.Created($"{RutaBase}/solicitudes/{solicitud.Folio}", acuse),
            EstadoRegistro.Existente => Results.Ok(acuse),
            _ => Results.Problem(statusCode: 409, title: "Ese ID de origen ya se usó con datos diferentes.")
        };
    }

    private sealed record BorradorAlmacenEntrada(Guid AreaSolicitanteId, string? Prioridad,
        IReadOnlyList<PartidaRequisicion>? Partidas);

    private static IResult ModuloRequerido() =>
        Results.Problem(statusCode: 401, title: "Selecciona un módulo simulado válido.");

    private sealed record ContingenciaEntrada(Guid OperacionUid, string? EstadoRespaldo, bool? EquipoRecuperado, string? Notas);

    private static string? ObtenerModulo(HttpContext context) =>
        context.Request.Headers["X-Servicio-Simulado"].ToString() switch
        {
            "urgencias" => "urgencias",
            "quirofano" => "quirofano",
            "piso-hospitalario" => "piso-hospitalario",
            _ => null
        };
}
