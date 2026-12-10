using System.Net;
using MediatR;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Donadores;
using TAHI_BancoSangre.Aplicacion.Inventario;
using TAHI_BancoSangre.Aplicacion.Solicitudes;

namespace TAHI_BancoSangre.Api.Demostracion;

internal static partial class EndpointsDemostracion
{
    private const string RutaBase = "/api/demo";
    internal const string PoliticaLimite = "demostracion";

    public static void MapearCasosDemostracion(this WebApplication app)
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

        demo.MapGet("/inventario", async (string? componente, string? estado, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ConsultarInventario(componente, estado), token)));

        demo.MapPost("/inventario/ingresos", async (RegistrarIngreso entrada, ISender sender, CancellationToken token) =>
        {
            var unidad = await sender.Send(entrada, token);
            return unidad is null
                ? Results.Problem(statusCode: 409, title: "El UID de la unidad ya está registrado.")
                : Results.Created($"{RutaBase}/inventario", unidad);
        });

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

        MapearSuministro(demo);
    }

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

    private static IResult ModuloRequerido() =>
        Results.Problem(statusCode: 401, title: "Selecciona un módulo simulado válido.");

    private static string? ObtenerModulo(HttpContext context) =>
        context.Request.Headers["X-Servicio-Simulado"].ToString() switch
        {
            "urgencias" => "urgencias",
            "quirofano" => "quirofano",
            "piso-hospitalario" => "piso-hospitalario",
            _ => null
        };
}
