using MediatR;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Solicitudes;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Api.Demostracion;

internal static partial class EndpointsDemostracion
{
    private static void MapearSuministro(RouteGroupBuilder demo)
    {
        demo.MapPost("/solicitudes/{folio}/adicionales", async (string folio, NuevaSolicitudAdicional entrada,
            HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            if (ObtenerModulo(contexto) is not { } modulo)
            {
                return ModuloRequerido();
            }

            return AcusarSolicitud(await sender.Send(new RecibirAdicional(modulo, folio, entrada), token));
        });

        demo.MapGet("/disponibilidad", async (string? componente, string? grupo, string? rh, HttpContext contexto,
            ISender sender, CancellationToken token) =>
            ObtenerModulo(contexto) is not null || EsOperador(contexto)
                ? Results.Ok(await sender.Send(new ConsultarDisponibilidad(componente, grupo, rh), token))
                : ModuloRequerido());

        demo.MapGet("/entregas/{folioEntrega}", async (string folioEntrega, HttpContext contexto, ISender sender,
            CancellationToken token) =>
        {
            if (ObtenerModulo(contexto) is not { } modulo)
            {
                return ModuloRequerido();
            }

            var entrega = await sender.Send(new ConsultarEntrega(modulo, folioEntrega), token);
            return entrega is null ? Results.NotFound() : Results.Ok(entrega);
        });

        var operaciones = demo.MapGroup("/suministro");
        operaciones.AddEndpointFilter((contexto, siguiente) =>
            EsOperador(contexto.HttpContext)
                ? siguiente(contexto)
                : ValueTask.FromResult<object?>(Results.Problem(statusCode: 403, title: "Selecciona al operador simulado de banco de sangre.")));

        operaciones.MapPost("/unidades/{unidadUid:guid}/liberacion", async (Guid unidadUid, DatosLiberacion entrada,
            ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new LiberarUnidad(unidadUid, entrada.Responsable), token)));

        operaciones.MapPost("/unidades/{unidadUid:guid}/bloqueo", async (Guid unidadUid, DatosBloqueo entrada,
            ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new BloquearUnidad(unidadUid, entrada.Motivo), token)));

        operaciones.MapPost("/solicitudes/{folio}/unidades/{unidadUid:guid}/cruce", async (string folio, Guid unidadUid,
            DatosCruce entrada, ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new RegistrarCruce(folio, unidadUid, entrada.UidMuestra,
                entrada.Compatible, entrada.Responsable), token)));

        operaciones.MapPost("/solicitudes/{folio}/reservas/{unidadUid:guid}", async (string folio, Guid unidadUid,
            ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new ReservarUnidad(folio, unidadUid), token)));

        operaciones.MapDelete("/solicitudes/{folio}/reservas/{unidadUid:guid}", async (string folio, Guid unidadUid,
            ISender sender, CancellationToken token) =>
            Results.Ok(await sender.Send(new CerrarReservaUnidad(folio, unidadUid), token)));

        operaciones.MapPost("/solicitudes/{folio}/entregas", async (string folio, DatosEntrega entrada,
            ISender sender, CancellationToken token) =>
        {
            var resultado = await sender.Send(new RegistrarEntrega(folio, entrada.UidOperacionOrigen, entrada.Unidades), token);
            return resultado.Estado switch
            {
                EstadoRegistro.Creado => Results.Created($"{RutaBase}/entregas/{resultado.Dato.FolioEntrega}", resultado.Dato),
                EstadoRegistro.Existente => Results.Ok(resultado.Dato),
                _ => Results.Problem(statusCode: 409, title: "Ese UID de operación ya se usó con otra entrega.")
            };
        });
    }

    private static bool EsOperador(HttpContext contexto) =>
        contexto.Request.Headers["X-Servicio-Simulado"].ToString() == "banco-sangre";

    private sealed record DatosLiberacion(string? Responsable);
    private sealed record DatosBloqueo(string? Motivo);
    private sealed record DatosCruce(Guid UidMuestra, bool? Compatible, string? Responsable);
    private sealed record DatosEntrega(Guid UidOperacionOrigen, Guid[]? Unidades);
}
