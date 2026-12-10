using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Solicitudes;

public interface ICancelacionSolicitud
{
    Task<EstadoSolicitud> CancelarAsync(string modulo, string folio, Guid uidOrigen, string motivo, CancellationToken token);
}

public sealed record CancelarSolicitud(string Modulo, string Folio, Guid UidCancelacionOrigen, string? Motivo)
    : IRequest<EstadoSolicitud>;

public sealed class CancelarSolicitudHandler(ICancelacionSolicitud solicitudes) : IRequestHandler<CancelarSolicitud, EstadoSolicitud>
{
    public Task<EstadoSolicitud> Handle(CancelarSolicitud request, CancellationToken cancellationToken) =>
        solicitudes.CancelarAsync(request.Modulo, Entrada.Texto(request.Folio, "folio"),
            Entrada.Uid(request.UidCancelacionOrigen, "uidCancelacionOrigen"),
            Entrada.Texto(request.Motivo, "motivo", 500), cancellationToken);
}
