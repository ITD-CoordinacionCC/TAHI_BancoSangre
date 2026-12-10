using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Donadores;
using TAHI_BancoSangre.Dominio.Donadores;

namespace TAHI_BancoSangre.Infraestructura.Demostracion;

public sealed class DonadoresEnMemoria : IDonadores
{
    private readonly Lock puerta = new();
    private readonly Dictionary<string, HistorialDonador> porReferencia = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, HistorialDonador> porUid = new();

    public DonadoresEnMemoria()
    {
        var donador = new Donador(Guid.Parse("50000000-0000-4000-8000-000000000001"), "DEMO-001", "Donador de prueba");
        Agregar(new HistorialDonador(donador, Array.AsReadOnly(new[]
        {
            new EventoDonador("Donación", new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero), "Registro ficticio")
        })));
    }

    public Registro<Donador> RegistrarOLocalizar(string referencia, string nombre)
    {
        lock (puerta)
        {
            if (porReferencia.TryGetValue(referencia, out var previo))
            {
                var estado = string.Equals(previo.Donador.Nombre, nombre, StringComparison.OrdinalIgnoreCase)
                    ? EstadoRegistro.Existente
                    : EstadoRegistro.Conflicto;
                return new Registro<Donador>(estado, previo.Donador);
            }

            var nuevo = new Donador(Guid.NewGuid(), referencia, nombre);
            Agregar(new HistorialDonador(nuevo, Array.Empty<EventoDonador>()));
            return new Registro<Donador>(EstadoRegistro.Creado, nuevo);
        }
    }

    public HistorialDonador? ConsultarHistorial(Guid uid)
    {
        lock (puerta)
        {
            return porUid.GetValueOrDefault(uid);
        }
    }

    Task<Registro<Donador>> IDonadores.RegistrarOLocalizarAsync(string referencia, string nombre, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(RegistrarOLocalizar(referencia, nombre));
    }

    Task<HistorialDonador?> IDonadores.ConsultarHistorialAsync(Guid uid, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(ConsultarHistorial(uid));
    }

    private void Agregar(HistorialDonador historial)
    {
        porReferencia.Add(historial.Donador.Referencia, historial);
        porUid.Add(historial.Donador.Uid, historial);
    }
}
