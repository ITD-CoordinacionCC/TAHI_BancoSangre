using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Suministro;

public sealed record ConsumoModulo(string Modulo, long Entregadas, long DevueltasRecibidas, long Transfundidas);
public interface IConsumoModulos
{
    Task<IReadOnlyList<ConsumoModulo>> ConsultarAsync(DateTimeOffset desde, DateTimeOffset hasta, CancellationToken token);
}
public sealed record ConsultarConsumo(DateTimeOffset Desde, DateTimeOffset Hasta) : IRequest<IReadOnlyList<ConsumoModulo>>;
public sealed class ConsultarConsumoHandler(IConsumoModulos consumo) : IRequestHandler<ConsultarConsumo, IReadOnlyList<ConsumoModulo>>
{
    public Task<IReadOnlyList<ConsumoModulo>> Handle(ConsultarConsumo request, CancellationToken cancellationToken)
    {
        if (request.Desde == default || request.Hasta <= request.Desde)
            throw new EntradaInvalida("periodo", "Indica un periodo con inicio anterior al fin.");
        return consumo.ConsultarAsync(request.Desde, request.Hasta, cancellationToken);
    }
}
