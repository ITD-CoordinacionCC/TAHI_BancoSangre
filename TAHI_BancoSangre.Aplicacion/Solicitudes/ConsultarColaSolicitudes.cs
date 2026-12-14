using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Solicitudes;

public sealed record SolicitudEnCola(string Folio, string Componente, string Prioridad,
    DateTimeOffset RecibidaEn, int PendientesDeEntrega);

public interface IColaSolicitudes
{
    Task<IReadOnlyList<SolicitudEnCola>> ConsultarAsync(CancellationToken token);
}

public sealed record ConsultarColaSolicitudes : IRequest<IReadOnlyList<SolicitudEnCola>>;

public sealed class ConsultarColaSolicitudesHandler(IColaSolicitudes solicitudes)
    : IRequestHandler<ConsultarColaSolicitudes, IReadOnlyList<SolicitudEnCola>>
{
    public Task<IReadOnlyList<SolicitudEnCola>> Handle(ConsultarColaSolicitudes request, CancellationToken cancellationToken) =>
        solicitudes.ConsultarAsync(cancellationToken);
}
