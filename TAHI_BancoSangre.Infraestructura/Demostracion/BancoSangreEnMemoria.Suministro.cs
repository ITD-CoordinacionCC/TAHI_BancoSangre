using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Solicitudes;
using TAHI_BancoSangre.Aplicacion.Suministro;
using TAHI_BancoSangre.Dominio.Inventario;

namespace TAHI_BancoSangre.Infraestructura.Demostracion;

public sealed partial class BancoSangreEnMemoria
{
    private readonly Dictionary<(string Folio, Guid UnidadUid), ResultadoCruce> cruces = new();
    private readonly Dictionary<Guid, string> reservasActivas = new();
    private readonly Dictionary<Guid, EntregaSuministro> entregasPorOperacion = new();
    private readonly Dictionary<string, EntregaSuministro> entregasPorFolio = new(StringComparer.Ordinal);

    public ResultadoCruce RegistrarCruce(string folio, Guid unidadUid, ResultadoCruce resultado)
    {
        lock (puerta)
        {
            var solicitud = BuscarSolicitud(folio);
            var unidad = BuscarUnidad(unidadUid);
            var clave = (folio, unidadUid);
            if (cruces.TryGetValue(clave, out var previo) && previo == resultado)
            {
                return previo;
            }

            if (solicitud.Estado.PendientesDeEntrega == 0 || unidad.Componente != solicitud.Datos.Componente
                || unidad.Estado != EstadoUnidad.Disponible || !unidad.EstaVigente(reloj.GetUtcNow()))
            {
                throw new ConflictoSuministro("El cruce requiere una solicitud pendiente y una unidad disponible y vigente del componente solicitado.");
            }

            cruces[clave] = resultado;
            return resultado;
        }
    }

    public EstadoSolicitud Reservar(string folio, Guid unidadUid)
    {
        lock (puerta)
        {
            var solicitud = BuscarSolicitud(folio);
            var unidad = BuscarUnidad(unidadUid);
            if (unidad.Estado == EstadoUnidad.Reservada && reservasActivas.GetValueOrDefault(unidadUid) == folio
                && unidad.EstaVigente(reloj.GetUtcNow()))
            {
                return solicitud.Estado;
            }

            if (unidad.Estado != EstadoUnidad.Disponible || !unidad.EstaVigente(reloj.GetUtcNow())
                || cruces.GetValueOrDefault((folio, unidadUid)) is not { Compatible: true })
            {
                throw new ConflictoSuministro("La reserva requiere una unidad disponible y vigente con cruce compatible para el folio.");
            }

            if (solicitud.Estado.PendientesDeEntrega <= solicitud.Estado.Reservadas)
            {
                throw new ConflictoSuministro("El folio no tiene saldo por reservar.");
            }

            reservasActivas.Add(unidadUid, folio);
            unidades[unidadUid] = unidad with { Estado = EstadoUnidad.Reservada };
            return solicitud.ActualizarSaldo(1, 0);
        }
    }

    public EstadoSolicitud CerrarReserva(string folio, Guid unidadUid)
    {
        lock (puerta)
        {
            var solicitud = BuscarSolicitud(folio);
            var unidad = BuscarUnidad(unidadUid);
            if (reservasActivas.GetValueOrDefault(unidadUid) != folio)
            {
                throw new ConflictoSuministro("La unidad no tiene una reserva activa para ese folio.");
            }

            reservasActivas.Remove(unidadUid);
            unidades[unidadUid] = unidad with { Estado = EstadoUnidad.Disponible };
            return solicitud.ActualizarSaldo(-1, 0);
        }
    }

    public Registro<EntregaSuministro> Entregar(string folio, Guid uidOperacion, IReadOnlyList<Guid> unidadesEntrega)
    {
        lock (puerta)
        {
            var solicitud = BuscarSolicitud(folio);
            if (entregasPorOperacion.TryGetValue(uidOperacion, out var anterior))
            {
                var resultado = anterior.FolioSolicitud == folio && anterior.Unidades.SequenceEqual(unidadesEntrega)
                    ? EstadoRegistro.Existente
                    : EstadoRegistro.Conflicto;
                return new(resultado, anterior);
            }

            var ahora = reloj.GetUtcNow();
            foreach (var uid in unidadesEntrega)
            {
                var unidad = BuscarUnidad(uid);
                if (unidad.Estado != EstadoUnidad.Reservada || reservasActivas.GetValueOrDefault(uid) != folio
                    || !unidad.EstaVigente(ahora)
                    || cruces.GetValueOrDefault((folio, uid)) is not { Compatible: true })
                {
                    throw new ConflictoSuministro("Cada unidad debe seguir vigente, con cruce compatible y reservada para el folio.");
                }
            }

            var folioEntrega = $"ENT-{Guid.NewGuid():N}";
            var entrega = new EntregaSuministro(folioEntrega, folio, Array.AsReadOnly(unidadesEntrega.ToArray()));
            foreach (var uid in unidadesEntrega)
            {
                reservasActivas.Remove(uid);
                unidades[uid] = unidades[uid] with { Estado = EstadoUnidad.Entregada };
            }

            solicitud.ActualizarSaldo(-unidadesEntrega.Count, unidadesEntrega.Count);
            entregasPorOperacion.Add(uidOperacion, entrega);
            entregasPorFolio.Add(folioEntrega, entrega);
            return new(EstadoRegistro.Creado, entrega);
        }
    }

    public EntregaSuministro? ConsultarEntrega(string modulo, string folioEntrega)
    {
        lock (puerta)
        {
            return entregasPorFolio.TryGetValue(folioEntrega, out var entrega)
                && BuscarSolicitud(entrega.FolioSolicitud).Modulo == modulo
                ? entrega : null;
        }
    }
}
