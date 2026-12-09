using MediatR;
using TAHI_BancoSangre.Dominio.Donadores;

namespace TAHI_BancoSangre.Aplicacion.Donadores;


public interface IDonadores
{
    Registro<Donador> RegistrarOLocalizar(string referencia, string nombre);
    HistorialDonador? ConsultarHistorial(Guid uid);
}

public sealed record RegistrarDonador(string? Referencia, string? Nombre) : IRequest<Registro<Donador>>;
public sealed record ConsultarHistorialDonador(Guid Uid) : IRequest<HistorialDonador?>;

public sealed class RegistrarDonadorHandler(IDonadores donadores)
    : IRequestHandler<RegistrarDonador, Registro<Donador>>
{
    public Task<Registro<Donador>> Handle(RegistrarDonador request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var referencia = Entrada.Texto(request.Referencia, "referencia", 64).ToUpperInvariant();
        var nombre = Entrada.Texto(request.Nombre, "nombre");
        return Task.FromResult(donadores.RegistrarOLocalizar(referencia, nombre));
    }
}

public sealed class ConsultarHistorialDonadorHandler(IDonadores donadores)
    : IRequestHandler<ConsultarHistorialDonador, HistorialDonador?>
{
    public Task<HistorialDonador?> Handle(ConsultarHistorialDonador request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(donadores.ConsultarHistorial(request.Uid));
    }
}
