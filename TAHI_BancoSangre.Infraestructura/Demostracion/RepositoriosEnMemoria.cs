using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Donadores;
using TAHI_BancoSangre.Aplicacion.Inventario;
using TAHI_BancoSangre.Aplicacion.Solicitudes;
using TAHI_BancoSangre.Dominio.Donadores;
using TAHI_BancoSangre.Dominio.Inventario;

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

    private void Agregar(HistorialDonador historial)
    {
        porReferencia.Add(historial.Donador.Referencia, historial);
        porUid.Add(historial.Donador.Uid, historial);
    }
}

public sealed class InventarioEnMemoria : IInventarioLectura, IInventarioEscritura
{
    private readonly Lock puerta = new();
    private readonly List<UnidadInventario> unidades =
    [
        new(Guid.NewGuid(), "ERITROCITOS", EstadoUnidad.Disponible),
        new(Guid.NewGuid(), "ERITROCITOS", EstadoUnidad.Reservada),
        new(Guid.NewGuid(), "ERITROCITOS", EstadoUnidad.Bloqueada),
        new(Guid.NewGuid(), "PLASMA", EstadoUnidad.Disponible)
    ];

    public bool RegistrarIngreso(UnidadInventario unidad)
    {
        lock (puerta)
        {
            if (unidades.Any(existente => existente.Uid == unidad.Uid))
            {
                return false;
            }

            unidades.Add(unidad);
            return true;
        }
    }

    public IReadOnlyList<UnidadInventario> Consultar(string? componente, EstadoUnidad? estado)
    {
        lock (puerta)
        {
            return unidades.Where(unidad =>
                (componente is null || string.Equals(componente, unidad.Componente, StringComparison.OrdinalIgnoreCase))
                && (estado is null || unidad.Estado == estado)).ToArray();
        }
    }
}

public sealed class SolicitudesEnMemoria : ISolicitudes
{
    private readonly Lock puerta = new();
    private readonly Dictionary<(string Modulo, Guid UidSolicitudOrigen), SolicitudRegistrada> porOrigen = new();
    private readonly Dictionary<(string Modulo, string Folio), EstadoSolicitud> porFolio = new();

    public Registro<EstadoSolicitud> Registrar(string modulo, DatosSolicitud datos)
    {
        var origen = (modulo, datos.UidSolicitudOrigen);
        lock (puerta)
        {
            if (porOrigen.TryGetValue(origen, out var previa))
            {
                var estado = previa.Datos == datos ? EstadoRegistro.Existente : EstadoRegistro.Conflicto;
                return new Registro<EstadoSolicitud>(estado, previa.Estado);
            }

            var folio = $"SOL-{Guid.NewGuid():N}";
            var nueva = new EstadoSolicitud(folio, "recibida", datos.Cantidad, 0, 0, datos.Cantidad, 0);
            porOrigen.Add(origen, new SolicitudRegistrada(datos, nueva));
            porFolio.Add((modulo, folio), nueva);
            return new Registro<EstadoSolicitud>(EstadoRegistro.Creado, nueva);
        }
    }

    public EstadoSolicitud? Consultar(string modulo, string folio)
    {
        lock (puerta)
        {
            return porFolio.GetValueOrDefault((modulo, folio));
        }
    }

    private sealed record SolicitudRegistrada(DatosSolicitud Datos, EstadoSolicitud Estado);
}
