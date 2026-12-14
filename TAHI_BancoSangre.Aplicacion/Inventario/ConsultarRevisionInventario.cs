using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Inventario;

public interface IRevisionInventario
{
    Task<long> ConsultarAsync(CancellationToken token);
}

public sealed record ConsultarRevisionInventario : IRequest<long>;

public sealed class ConsultarRevisionInventarioHandler(IRevisionInventario inventario)
    : IRequestHandler<ConsultarRevisionInventario, long>
{
    public Task<long> Handle(ConsultarRevisionInventario request, CancellationToken cancellationToken) =>
        inventario.ConsultarAsync(cancellationToken);
}
