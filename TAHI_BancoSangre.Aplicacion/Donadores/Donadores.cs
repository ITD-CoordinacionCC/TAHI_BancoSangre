using MediatR;
using TAHI_BancoSangre.Dominio.Donadores;

namespace TAHI_BancoSangre.Aplicacion.Donadores;


public interface IDonadores
{
    Task<Registro<Donador>> RegistrarOLocalizarAsync(string referencia, string nombre, CancellationToken token);
    Task<HistorialDonador?> ConsultarHistorialAsync(Guid uid, CancellationToken token);
}

public interface IEstadisticasDonadores
{
    Task<EstadisticasDonadores> ConsultarAsync(DateTimeOffset desde, DateTimeOffset hasta, CancellationToken token);
}

public sealed record RegistrarDonador(string? Referencia, string? Nombre) : IRequest<Registro<Donador>>;
public sealed record ConsultarHistorialDonador(Guid Uid) : IRequest<HistorialDonador?>;
public sealed record ConsultarEstadisticasDonadores(DateTimeOffset Desde, DateTimeOffset Hasta)
    : IRequest<EstadisticasDonadores>;
public sealed record EstadisticasDonadores(long DonadoresUnicos, long Evaluaciones, long Donaciones);

public sealed class RegistrarDonadorHandler(IDonadores donadores)
    : IRequestHandler<RegistrarDonador, Registro<Donador>>
{
    public Task<Registro<Donador>> Handle(RegistrarDonador request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var referencia = Entrada.Texto(request.Referencia, "referencia", 64).ToUpperInvariant();
        var nombre = Entrada.Texto(request.Nombre, "nombre");
        return donadores.RegistrarOLocalizarAsync(referencia, nombre, cancellationToken);
    }
}

public sealed class ConsultarHistorialDonadorHandler(IDonadores donadores)
    : IRequestHandler<ConsultarHistorialDonador, HistorialDonador?>
{
    public Task<HistorialDonador?> Handle(ConsultarHistorialDonador request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return donadores.ConsultarHistorialAsync(request.Uid, cancellationToken);
    }
}

public sealed class ConsultarEstadisticasDonadoresHandler(IEstadisticasDonadores estadisticas)
    : IRequestHandler<ConsultarEstadisticasDonadores, EstadisticasDonadores>
{
    public Task<EstadisticasDonadores> Handle(ConsultarEstadisticasDonadores request, CancellationToken cancellationToken)
    {
        if (request.Desde == default || request.Hasta <= request.Desde)
        {
            throw new EntradaInvalida("periodo", "Indica un periodo con inicio anterior al fin.");
        }

        return estadisticas.ConsultarAsync(request.Desde, request.Hasta, cancellationToken);
    }
}
