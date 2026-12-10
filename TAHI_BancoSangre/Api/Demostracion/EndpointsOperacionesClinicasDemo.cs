using MediatR;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Api.Demostracion;

internal static partial class EndpointsDemostracion
{
    private static void MapearOperacionesClinicasDemo(RouteGroupBuilder demo)
    {
        demo.MapPost("/solicitudes/{folio}/liberaciones-anticipadas", async (string folio, DatosLiberacionAnticipada datos,
            HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            if (!EsMedicoSimulado(contexto)) return ModuloRequerido();
            var resultado = await sender.Send(new SolicitarLiberacionAnticipadaDemo(folio, datos.IdOperacion,
                datos.Motivo, datos.Unidades), token);
            return ResponderOperacionDemo(resultado);
        });

        demo.MapPost("/liberaciones-anticipadas/{uid:guid}/autorizacion", async (Guid uid,
            HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            if (!EsOperadorBanco(contexto)) return ModuloRequerido();
            return ResponderOperacionDemo(await sender.Send(new AutorizarLiberacionAnticipadaDemo(uid), token));
        });

        demo.MapGet("/liberaciones-anticipadas/{uid:guid}", async (Guid uid,
            HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            if (!EsMedicoSimulado(contexto) && !EsOperadorBanco(contexto)) return ModuloRequerido();
            var resultado = await sender.Send(new ConsultarLiberacionAnticipadaDemo(uid), token);
            return resultado is null ? Results.NotFound() : Results.Ok(resultado);
        });

        demo.MapPost("/devoluciones/{uid:guid}/resolucion", async (Guid uid, DatosResolucionDevolucion datos,
            HttpContext contexto, ISender sender, CancellationToken token) =>
        {
            if (!EsOperadorBanco(contexto)) return ModuloRequerido();
            return ResponderOperacionDemo(await sender.Send(new ResolverDevolucionDemo(uid, datos.IdOperacion,
                datos.Disposicion, datos.Motivo, datos.Evidencia), token));
        });
    }

    private static bool EsMedicoSimulado(HttpContext contexto) =>
        contexto.Request.Headers["X-Servicio-Simulado"].ToString() == "medico-urgencias";

    private static IResult ResponderOperacionDemo<T>(Registro<T> registro) =>
        Results.Json(registro.Dato, statusCode: registro.Estado == EstadoRegistro.Creado ? 201 : 200);

    private sealed record DatosLiberacionAnticipada(Guid IdOperacion, string? Motivo, Guid[]? Unidades);
    private sealed record DatosResolucionDevolucion(Guid IdOperacion, string? Disposicion, string? Motivo, string? Evidencia);
}
