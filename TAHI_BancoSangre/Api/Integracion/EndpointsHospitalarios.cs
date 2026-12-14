using System.Data.Common;
using MediatR;
using Microsoft.AspNetCore.Http.Features;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Solicitudes;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Api.Integracion;

internal static class EndpointsHospitalarios
{
    private const int LimiteCuerpo = 8192;

    internal static void MapearIntegracionHospitalaria(this WebApplication app, SeguridadServicios seguridad)
    {
        app.UseWhen(ctx => ctx.Request.Path.StartsWithSegments("/api/v1"), rama => rama.Use(async (ctx, next) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            if (ctx.Request.ContentLength > LimiteCuerpo)
            {
                await Problema(413).ExecuteAsync(ctx);
                return;
            }
            if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limite)
                limite.MaxRequestBodySize = LimiteCuerpo;
            await next(ctx);
        }));

        var rutas = app.MapGroup("/api/v1").RequireRateLimiting(SeguridadServicios.Limite);
        rutas.AddEndpointFilter(async (invocacion, siguiente) =>
        {
            try
            {
                return await siguiente(invocacion);
            }
            catch (EntradaInvalida invalida)
            {
                return Problema(400, $"{invalida.Campo}: {invalida.Message}");
            }
            catch (RecursoNoEncontrado)
            {
                return Problema(404);
            }
            catch (ConflictoSuministro conflicto)
            {
                return Problema(409, conflicto.Message);
            }
            catch (DbException error)
            {
                app.Logger.LogError("Error de persistencia {Codigo} en integración hospitalaria.", error.ErrorCode);
                return Problema(503);
            }
        });

        string Modulo(HttpContext contexto) => seguridad.Obtener(contexto.User)!.Modulo;

        rutas.MapGet("/disponibilidad", async (string? componente, string? grupo, string? rh,
            ISender sender, CancellationToken token) =>
        {
            var disponibilidad = await sender.Send(new ConsultarDisponibilidad(componente, grupo, rh), token);
            return Results.Ok(new
            {
                disponibilidad.Componente,
                disponibilidad.Disponibles,
                ConsultadoEn = disponibilidad.ConsultadoEn.UtcDateTime
            });
        }).RequireAuthorization(SeguridadServicios.Leer);

        rutas.MapPost("/solicitudes", async (NuevaSolicitud datos, HttpContext ctx, ISender sender, CancellationToken token) =>
            Acuse(await sender.Send(new RecibirSolicitud(Modulo(ctx), datos), token)))
            .RequireAuthorization(SeguridadServicios.Solicitar);

        rutas.MapPost("/solicitudes/{folio}/adicionales", async (
            string folio, NuevaSolicitudAdicional datos, HttpContext ctx, ISender sender, CancellationToken token) =>
            Acuse(await sender.Send(new RecibirAdicional(Modulo(ctx), folio, datos), token)))
            .RequireAuthorization(SeguridadServicios.Solicitar);

        rutas.MapPatch("/solicitudes/{folio}", async (
            string folio, DatosModificacion datos, HttpContext ctx, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ModificarSolicitud(Modulo(ctx), folio, datos.IdOperacionOrigen,
                datos.Cantidad, datos.Prioridad, datos.Motivo), token)))
            .RequireAuthorization(SeguridadServicios.Solicitar);

        rutas.MapPost("/solicitudes/{folio}/cancelacion", async (
            string folio, DatosCancelacion datos, HttpContext ctx, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new CancelarSolicitud(Modulo(ctx), folio, datos.IdOperacionOrigen, datos.Motivo), token)))
            .RequireAuthorization(SeguridadServicios.Solicitar);

        rutas.MapGet("/solicitudes/{folio}", async (string folio, HttpContext ctx, ISender sender, CancellationToken token) =>
            await sender.Send(new ConsultarSolicitud(Modulo(ctx), folio), token) is { } estado
                ? Results.Ok(estado) : Problema(404))
            .RequireAuthorization(SeguridadServicios.Leer);

        rutas.MapGet("/entregas/{folioEntrega}", async (
            string folioEntrega, HttpContext ctx, ISender sender, CancellationToken token) =>
            await sender.Send(new ConsultarEntrega(Modulo(ctx), folioEntrega), token) is { } entrega
                ? Results.Ok(entrega) : Problema(404))
            .RequireAuthorization(SeguridadServicios.Leer);

        rutas.MapPost("/entregas/{folioEntrega}/recepciones", async (
            string folioEntrega, DatosRecepcion datos, HttpContext ctx, ISender sender, CancellationToken token) =>
        {
            var acuse = await sender.Send(new ConfirmarRecepcionPorEntrega(Modulo(ctx), folioEntrega,
                datos.IdOperacionOrigen, datos.UnidadesRecibidas, datos.Observacion), token);
            return Results.Json(new { idRegistro = acuse.RecepcionUid }, statusCode: acuse.Creada ? 201 : 200);
        }).RequireAuthorization(SeguridadServicios.Recibir);

        rutas.MapPost("/entregas/{folioEntrega}/unidades/{unidadUid:guid}/destinos", async (
            string folioEntrega, Guid unidadUid, DatosDestino datos, HttpContext ctx, ISender sender, CancellationToken token) =>
            AcuseOperacion(await sender.Send(new ReportarTransfusion(Modulo(ctx), folioEntrega, unidadUid,
                datos.IdOperacionOrigen, datos.Destino, datos.InformadoEn), token)))
            .RequireAuthorization(SeguridadServicios.ReportarDestino);

        rutas.MapPost("/entregas/{folioEntrega}/unidades/{unidadUid:guid}/devoluciones", async (
            string folioEntrega, Guid unidadUid, DatosDevolucion datos, HttpContext ctx, ISender sender, CancellationToken token) =>
            AcuseOperacion(await sender.Send(new SolicitarDevolucion(Modulo(ctx), folioEntrega, unidadUid,
                datos.IdOperacionOrigen, datos.Motivo), token)))
            .RequireAuthorization(SeguridadServicios.SolicitarDevolucion);

        rutas.MapPost("/reportes-eventos", async (
            DatosEvento datos, HttpContext ctx, ISender sender, CancellationToken token) =>
            AcuseOperacion(await sender.Send(new ReportarEventoAdverso(Modulo(ctx), datos.IdOperacionOrigen, null,
                datos.UidPaciente, "POSIBLE_EVENTO_ADVERSO", datos.Descripcion,
                datos.UnidadUid is { } uid ? [uid] : null, datos.FolioEntrega, datos.FolioSolicitud), token)))
            .RequireAuthorization(SeguridadServicios.ReportarEvento);
    }

    private static IResult Acuse(Registro<EstadoSolicitud> registro)
    {
        var solicitud = registro.Dato;
        object cuerpo = solicitud.FolioOriginal is { } original
            ? new { solicitud.Folio, FolioOriginal = original, Estado = "recibida" }
            : new { solicitud.Folio, Estado = "recibida" };
        return registro.Estado switch
        {
            EstadoRegistro.Creado => Results.Created($"/api/v1/solicitudes/{solicitud.Folio}", cuerpo),
            EstadoRegistro.Existente => Results.Ok(cuerpo),
            _ => Problema(409, "El UID de origen ya se registró con otros datos.")
        };
    }

    private static IResult AcuseOperacion(Registro<Guid> registro) => registro.Estado switch
    {
        EstadoRegistro.Creado => Results.Json(new { idRegistro = registro.Dato }, statusCode: 201),
        EstadoRegistro.Existente => Results.Ok(new { idRegistro = registro.Dato }),
        _ => Problema(409, "El UID de origen ya se registró con otros datos.")
    };

    internal static IResult Problema(int estado, string? detalle = null)
    {
        var (codigo, titulo) = estado switch
        {
            400 => ("datos_invalidos", "Datos inválidos"),
            401 => ("sin_autenticacion", "Credenciales ausentes o inválidas"),
            403 => ("sin_permiso", "Operación no autorizada"),
            404 => ("no_encontrado", "Recurso no encontrado"),
            409 => ("conflicto", "Conflicto de operación"),
            413 => ("solicitud_excede_tamano", "Solicitud demasiado grande"),
            415 => ("formato_no_admitido", "Formato no admitido"),
            429 => ("limite", "Límite de solicitudes excedido"),
            503 => ("indisponible", "Dependencia temporalmente indisponible"),
            _ => ("error_http", "La operación no se completó")
        };
        return Results.Problem(statusCode: estado, title: titulo, detail: detalle,
            extensions: new Dictionary<string, object?> { ["codigo"] = codigo });
    }

    private sealed record DatosRecepcion(Guid IdOperacionOrigen, Guid[]? UnidadesRecibidas, string? Observacion);
    private sealed record DatosModificacion(Guid IdOperacionOrigen, int Cantidad, string? Prioridad, string? Motivo);
    private sealed record DatosCancelacion(Guid IdOperacionOrigen, string? Motivo);
    private sealed record DatosDestino(Guid IdOperacionOrigen, string? Destino, DateTimeOffset? InformadoEn);
    private sealed record DatosDevolucion(Guid IdOperacionOrigen, string? Motivo);
    private sealed record DatosEvento(Guid IdOperacionOrigen, string? Descripcion, string? FolioEntrega,
        string? FolioSolicitud, Guid? UnidadUid, Guid? UidPaciente);
}
