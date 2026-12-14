using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Estado;

public sealed record ConsultarEstado : IRequest<EstadoApi>;

public sealed record EstadoApi(string Servicio, string Estado);

public sealed class ConsultarEstadoHandler : IRequestHandler<ConsultarEstado, EstadoApi>
{
    public Task<EstadoApi> Handle(ConsultarEstado request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new EstadoApi("Banco de Sangre", "operativa"));
    }
}
