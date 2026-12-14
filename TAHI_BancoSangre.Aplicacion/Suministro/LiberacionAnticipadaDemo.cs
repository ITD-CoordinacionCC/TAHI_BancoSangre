using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Suministro;

public interface ILiberacionAnticipadaDemo
{
    Task<Registro<DetalleLiberacionAnticipada>> SolicitarAsync(Guid uid, Guid solicitud, string motivo,
        IReadOnlyList<Guid> unidades, CancellationToken token);
    Task<Registro<DetalleLiberacionAnticipada>> AutorizarAsync(Guid uid, CancellationToken token);
    Task<DetalleLiberacionAnticipada?> ConsultarAsync(Guid uid, CancellationToken token);
}

public sealed record DetalleLiberacionAnticipada(Guid Uid, string FolioSolicitud, string Estado, string Motivo,
    Guid SolicitadaPorUid, DateTime SolicitadaEn, IReadOnlyList<Guid> Unidades, string? FolioEntrega,
    Guid? AutorizadaPorUid, DateTime? AutorizadaEn, string? VersionReglas, IReadOnlyList<Guid>? UnidadesConCrucePendiente = null);

public sealed record SolicitarLiberacionAnticipadaDemo(string Folio, Guid Uid, string? Motivo, Guid[]? Unidades)
    : IRequest<Registro<DetalleLiberacionAnticipada>>;
public sealed record AutorizarLiberacionAnticipadaDemo(Guid Uid) : IRequest<Registro<DetalleLiberacionAnticipada>>;
public sealed record ConsultarLiberacionAnticipadaDemo(Guid Uid) : IRequest<DetalleLiberacionAnticipada?>;

public sealed class LiberacionAnticipadaDemoHandler(ILiberacionAnticipadaDemo liberaciones) :
    IRequestHandler<SolicitarLiberacionAnticipadaDemo, Registro<DetalleLiberacionAnticipada>>,
    IRequestHandler<AutorizarLiberacionAnticipadaDemo, Registro<DetalleLiberacionAnticipada>>,
    IRequestHandler<ConsultarLiberacionAnticipadaDemo, DetalleLiberacionAnticipada?>
{
    public Task<Registro<DetalleLiberacionAnticipada>> Handle(SolicitarLiberacionAnticipadaDemo request, CancellationToken token)
    {
        var folio = Entrada.Texto(request.Folio, "folio");
        if (!folio.StartsWith("SOL-", StringComparison.OrdinalIgnoreCase) || !Guid.TryParseExact(folio[4..], "N", out var solicitud) || solicitud == Guid.Empty)
            throw new EntradaInvalida("folio", "Indica un folio de solicitud válido.");
        if (request.Unidades is not { Length: >= 1 and <= 50 } unidades
            || unidades.Contains(Guid.Empty) || unidades.Distinct().Count() != unidades.Length)
            throw new EntradaInvalida("unidades", "Indica de 1 a 50 UID de unidades distintos.");

        return liberaciones.SolicitarAsync(Entrada.Uid(request.Uid, "idOperacion"), solicitud,
            Entrada.Texto(request.Motivo, "motivo", 500), unidades.Order().ToArray(), token);
    }

    public Task<Registro<DetalleLiberacionAnticipada>> Handle(AutorizarLiberacionAnticipadaDemo request, CancellationToken token) =>
        liberaciones.AutorizarAsync(Entrada.Uid(request.Uid, "uid"), token);

    public Task<DetalleLiberacionAnticipada?> Handle(ConsultarLiberacionAnticipadaDemo request, CancellationToken token) =>
        liberaciones.ConsultarAsync(Entrada.Uid(request.Uid, "uid"), token);
}
