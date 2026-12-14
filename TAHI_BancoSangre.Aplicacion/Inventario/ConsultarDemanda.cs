using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Inventario;

public sealed record DemandaComponente(string Componente, long Solicitadas, long Entregadas, long Pendientes);
public interface IDemandaInventario
{
    Task<IReadOnlyList<DemandaComponente>> ConsultarAsync(DateTimeOffset desde, DateTimeOffset hasta, CancellationToken token);
}
public sealed record ConsultarDemanda(DateTimeOffset Desde, DateTimeOffset Hasta) : IRequest<IReadOnlyList<DemandaComponente>>;
public sealed class ConsultarDemandaHandler(IDemandaInventario demanda) : IRequestHandler<ConsultarDemanda, IReadOnlyList<DemandaComponente>>
{
    public Task<IReadOnlyList<DemandaComponente>> Handle(ConsultarDemanda request, CancellationToken token)
    {
        if (request.Desde == default || request.Hasta <= request.Desde)
            throw new EntradaInvalida("periodo", "Indica un periodo con inicio anterior al fin.");
        return demanda.ConsultarAsync(request.Desde, request.Hasta, token);
    }
}
