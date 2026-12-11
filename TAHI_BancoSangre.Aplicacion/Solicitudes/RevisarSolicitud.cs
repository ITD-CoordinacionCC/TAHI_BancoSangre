using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Solicitudes;

public sealed record ModificarSolicitud(string Modulo, string Folio, Guid OperacionUid, int Cantidad,
    string? Prioridad, string? Motivo) : IRequest<EstadoSolicitud>;
public sealed record RevisarSolicitud(string Folio, Guid OperacionUid, string? Decision, string? Prioridad,
    Guid? TriageUid, string? Motivo) : IRequest;
public sealed record CambioSolicitud(Guid SolicitudUid, string Modulo, Guid OperacionUid, int Cantidad,
    string Prioridad, string Motivo);
public sealed record RevisionSolicitud(Guid SolicitudUid, Guid OperacionUid, string Decision, string Prioridad,
    Guid? TriageUid, string Motivo);
public interface ICambiosSolicitud
{
    Task ModificarAsync(CambioSolicitud datos, CancellationToken token);
    Task RevisarAsync(RevisionSolicitud datos, CancellationToken token);
}

internal static class FoliosSolicitud
{
    public static Guid ObtenerUid(string? folio)
    {
        var valor = Entrada.Texto(folio, "folio");
        if (!valor.StartsWith("SOL-", StringComparison.OrdinalIgnoreCase)
            || !Guid.TryParseExact(valor[4..], "N", out var uid) || uid == Guid.Empty)
            throw new EntradaInvalida("folio", "Indica un folio SOL- válido.");
        return uid;
    }
}

public sealed class ModificarSolicitudHandler(ICambiosSolicitud cambios, ISolicitudes solicitudes)
    : IRequestHandler<ModificarSolicitud, EstadoSolicitud>
{
    public async Task<EstadoSolicitud> Handle(ModificarSolicitud datos, CancellationToken token)
    {
        var uid = FoliosSolicitud.ObtenerUid(datos.Folio);
        await cambios.ModificarAsync(new(uid, datos.Modulo, Entrada.Uid(datos.OperacionUid, "operacionUid"),
            Entrada.CantidadPositiva(datos.Cantidad), PrioridadSolicitud.Validar(datos.Prioridad),
            Entrada.Texto(datos.Motivo, "motivo", 500)), token);
        return await solicitudes.ConsultarAsync(datos.Modulo, $"SOL-{uid:N}", token)
            ?? throw new RecursoNoEncontrado("No se encontró la solicitud.");
    }
}

public sealed class RevisarSolicitudHandler(ICambiosSolicitud cambios) : IRequestHandler<RevisarSolicitud>
{
    public Task Handle(RevisarSolicitud datos, CancellationToken token)
    {
        var decision = Entrada.Codigo(datos.Decision, "decision", 24);
        if (decision is not ("ACEPTAR" or "PEDIR_CORRECCION" or "RECHAZAR"))
            throw new EntradaInvalida("decision", "Usa ACEPTAR, PEDIR_CORRECCION o RECHAZAR.");
        return cambios.RevisarAsync(new(FoliosSolicitud.ObtenerUid(datos.Folio),
            Entrada.Uid(datos.OperacionUid, "operacionUid"), decision, PrioridadSolicitud.Validar(datos.Prioridad),
            datos.TriageUid is Guid triage ? Entrada.Uid(triage, "triageUid") : null,
            Entrada.Texto(datos.Motivo, "motivo", 500)), token);
    }
}
