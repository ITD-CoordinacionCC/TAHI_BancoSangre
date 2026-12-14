using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Inventario;
using TAHI_BancoSangre.Aplicacion.Solicitudes;
using TAHI_BancoSangre.Aplicacion.Suministro;
using TAHI_BancoSangre.Dominio.Inventario;

namespace TAHI_BancoSangre.Infraestructura.Demostracion;

public sealed partial class BancoSangreEnMemoria : IInventarioLectura, IInventarioEscritura, ISolicitudes, ISuministro
{
    // Inventario, reservas y folios cambian dentro de la misma sección crítica de la demo.
    private readonly Lock puerta = new();
    private readonly TimeProvider reloj;
    private readonly Dictionary<Guid, UnidadInventario> unidades;
    private readonly Dictionary<Guid, LiberacionUnidad> liberaciones = new();
    private readonly Dictionary<Guid, BloqueoUnidad> bloqueos = new();

    public BancoSangreEnMemoria(TimeProvider reloj)
    {
        this.reloj = reloj;
        var caducidadFicticia = reloj.GetUtcNow().AddDays(7);
        UnidadInventario[] iniciales =
        [
            new(Guid.NewGuid(), "ERITROCITOS", EstadoUnidad.Disponible, "DEMO", caducidadFicticia, "O", "POSITIVO"),
            new(Guid.NewGuid(), "ERITROCITOS", EstadoUnidad.Reservada, "DEMO", caducidadFicticia, "O", "POSITIVO"),
            new(Guid.NewGuid(), "ERITROCITOS", EstadoUnidad.Bloqueada, "DEMO", caducidadFicticia, "O", "POSITIVO"),
            new(Guid.NewGuid(), "PLASMA_FRESCO_CONGELADO", EstadoUnidad.Disponible, "DEMO", caducidadFicticia)
        ];
        unidades = iniciales.ToDictionary(unidad => unidad.Uid);
    }

    public bool RegistrarIngreso(UnidadInventario unidad)
    {
        lock (puerta)
        {
            return unidades.TryAdd(unidad.Uid, unidad);
        }
    }

    public IReadOnlyList<UnidadInventario> Consultar(string? componente, EstadoUnidad? estado)
    {
        lock (puerta)
        {
            return unidades.Values.Where(unidad =>
                (componente is null || string.Equals(componente, unidad.Componente, StringComparison.OrdinalIgnoreCase))
                && (estado is null || unidad.Estado == estado)).ToArray();
        }
    }

    public Disponibilidad ConsultarDisponibilidad(string componente, string? grupo, string? rh)
    {
        ValidarComponenteDemo(componente);
        lock (puerta)
        {
            var ahora = reloj.GetUtcNow();
            var disponibles = unidades.Values.Count(unidad =>
                unidad.Estado == EstadoUnidad.Disponible && unidad.EstaVigente(ahora)
                && unidad.Componente == componente
                && (grupo is null || grupo == unidad.Grupo)
                && (rh is null || rh == unidad.Rh));
            return new(componente, disponibles, ahora);
        }
    }

    public LiberacionUnidad Liberar(Guid unidadUid, string responsable)
    {
        lock (puerta)
        {
            var unidad = BuscarUnidad(unidadUid);
            var ahora = reloj.GetUtcNow();
            if (unidad.Estado == EstadoUnidad.Disponible && unidad.EstaVigente(ahora)
                && liberaciones.TryGetValue(unidadUid, out var previa) && previa.Responsable == responsable)
            {
                return previa;
            }

            if (unidad.Estado != EstadoUnidad.PendienteLiberacion || !unidad.EstaVigente(ahora))
            {
                throw new ConflictoSuministro("Solo se puede liberar una unidad vigente pendiente de liberación.");
            }

            var liberacion = new LiberacionUnidad(unidadUid, responsable, ahora);
            liberaciones.Add(unidadUid, liberacion);
            unidades[unidadUid] = unidad with { Estado = EstadoUnidad.Disponible };
            return liberacion;
        }
    }

    public BloqueoUnidad Bloquear(Guid unidadUid, string motivo)
    {
        lock (puerta)
        {
            var unidad = BuscarUnidad(unidadUid);
            if (unidad.Estado == EstadoUnidad.Entregada)
            {
                throw new ConflictoSuministro("La unidad ya fue entregada.");
            }

            if (bloqueos.TryGetValue(unidadUid, out var bloqueoPrevio))
            {
                return bloqueoPrevio.Motivo == motivo
                    ? bloqueoPrevio
                    : throw new ConflictoSuministro("La unidad ya está bloqueada con otro motivo.");
            }

            if (reservasActivas.Remove(unidadUid, out var folio))
            {
                BuscarSolicitud(folio).ActualizarSaldo(-1, 0);
            }

            unidades[unidadUid] = unidad with { Estado = EstadoUnidad.Bloqueada };
            var bloqueo = new BloqueoUnidad(unidadUid, motivo, folio);
            bloqueos.Add(unidadUid, bloqueo);
            return bloqueo;
        }
    }

    private static void ValidarComponenteDemo(string componente)
    {
        if (componente is not ("ERITROCITOS" or "PLASMA_FRESCO_CONGELADO" or "PLAQUETAS" or "CRIOPRECIPITADO"))
            throw new EntradaInvalida("componente", "El componente no está habilitado.");
    }

    private UnidadInventario BuscarUnidad(Guid uid) => unidades.TryGetValue(uid, out var unidad)
        ? unidad
        : throw new RecursoNoEncontrado("La unidad no existe.");
}
