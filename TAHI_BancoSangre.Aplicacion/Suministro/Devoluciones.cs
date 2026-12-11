using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Suministro;

public interface IDevoluciones
{
    Task<Registro<Guid>> SolicitarAsync(string modulo, Guid entrega, Guid unidad, Guid origen, string motivo, CancellationToken token);
    Task<bool> RecibirAsync(Guid devolucion, Guid operacion, string condicion, CancellationToken token);
    Task<DetalleDevolucion?> ConsultarAsync(Guid devolucion, CancellationToken token);
    Task<Registro<DetalleDevolucion>> ResolverAsync(Guid devolucion, Guid operacion, string disposicion, string motivo,
        string? evidencia, string? protocolo, CancellationToken token);
}

public sealed record DetalleDevolucion(Guid Uid, string FolioEntrega, Guid UnidadUid, string Estado,
    string Motivo, DateTime SolicitadaEn, DateTime? RecibidaEn, Guid? RecibidaPorUid, string? CondicionObservada,
    DateTime? ResueltaEn, Guid? ResueltaPorUid, string? CodigoResolucion, string? MotivoResolucion = null, string? EvidenciaResolucion = null);

public sealed record ConsultarDevolucion(Guid Devolucion) : IRequest<DetalleDevolucion?>;

public sealed class ConsultarDevolucionHandler(IDevoluciones devoluciones)
    : IRequestHandler<ConsultarDevolucion, DetalleDevolucion?>
{
    public Task<DetalleDevolucion?> Handle(ConsultarDevolucion request, CancellationToken cancellationToken) =>
        devoluciones.ConsultarAsync(Entrada.Uid(request.Devolucion, "devolucion"), cancellationToken);
}

public sealed record SolicitarDevolucion(string Modulo, string FolioEntrega, Guid Unidad, Guid IdOperacionOrigen, string? Motivo)
    : IRequest<Registro<Guid>>;
public sealed record RecibirDevolucion(Guid Devolucion, Guid IdOperacion, string? Condicion) : IRequest<bool>;

public sealed class SolicitarDevolucionHandler(IDevoluciones devoluciones) : IRequestHandler<SolicitarDevolucion, Registro<Guid>>
{
    public Task<Registro<Guid>> Handle(SolicitarDevolucion request, CancellationToken cancellationToken)
    {
        var folio = Entrada.Texto(request.FolioEntrega, "folioEntrega");
        if (!folio.StartsWith("ENT-", StringComparison.OrdinalIgnoreCase) || !Guid.TryParseExact(folio[4..], "N", out var entrega) || entrega == Guid.Empty)
            throw new EntradaInvalida("folioEntrega", "Indica un folio de entrega válido.");
        return devoluciones.SolicitarAsync(request.Modulo, entrega, Entrada.Uid(request.Unidad, "unidadUid"),
            Entrada.Uid(request.IdOperacionOrigen, "idOperacionOrigen"), Entrada.Texto(request.Motivo, "motivo", 500), cancellationToken);
    }
}

public sealed class RecibirDevolucionHandler(IDevoluciones devoluciones) : IRequestHandler<RecibirDevolucion, bool>
{
    public Task<bool> Handle(RecibirDevolucion request, CancellationToken cancellationToken) =>
        devoluciones.RecibirAsync(Entrada.Uid(request.Devolucion, "devolucion"), Entrada.Uid(request.IdOperacion, "idOperacion"),
            Entrada.Texto(request.Condicion, "condicion", 500), cancellationToken);
}

public sealed record ResolverDevolucion(Guid Devolucion, Guid IdOperacion, string? Disposicion, string? Motivo, string? Evidencia, string? Protocolo = null)
    : IRequest<Registro<DetalleDevolucion>>;

public sealed class ResolverDevolucionHandler(IDevoluciones devoluciones)
    : IRequestHandler<ResolverDevolucion, Registro<DetalleDevolucion>>
{
    public Task<Registro<DetalleDevolucion>> Handle(ResolverDevolucion request, CancellationToken token)
    {
        var disposicion = Entrada.Codigo(request.Disposicion, "disposicion", 24);
        if (disposicion is not ("REINCORPORAR" or "RECHAZAR" or "BAJA"))
            throw new EntradaInvalida("disposicion", "Usa REINCORPORAR, RECHAZAR o BAJA.");
        var evidencia = disposicion == "REINCORPORAR" || request.Evidencia is not null
            ? Entrada.Texto(request.Evidencia, "evidencia", 500)
            : null;
        return devoluciones.ResolverAsync(Entrada.Uid(request.Devolucion, "devolucion"),
            Entrada.Uid(request.IdOperacion, "idOperacion"), disposicion, Entrada.Texto(request.Motivo, "motivo", 500),
            evidencia, request.Protocolo, token);
    }
}
