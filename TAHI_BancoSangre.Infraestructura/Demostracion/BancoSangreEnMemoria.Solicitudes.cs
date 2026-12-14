using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Solicitudes;

namespace TAHI_BancoSangre.Infraestructura.Demostracion;

public sealed partial class BancoSangreEnMemoria
{
    private readonly Dictionary<(string Modulo, Guid UidSolicitudOrigen), SolicitudRegistrada> porOrigen = new();
    private readonly Dictionary<string, SolicitudRegistrada> porFolio = new(StringComparer.Ordinal);

    public Registro<EstadoSolicitud> Registrar(string modulo, DatosSolicitud datos)
    {
        lock (puerta)
        {
            return RegistrarSolicitud(modulo, datos, null);
        }
    }

    public Registro<EstadoSolicitud> RegistrarAdicional(string modulo, string folioOriginal, DatosAdicional datos)
    {
        lock (puerta)
        {
            if (!porFolio.TryGetValue(folioOriginal, out var original) || original.Modulo != modulo)
            {
                throw new RecursoNoEncontrado("La solicitud original no existe para ese módulo.");
            }

            var adicional = new DatosSolicitud(datos.UidSolicitudOrigen, original.Datos.UidPaciente,
                datos.Componente, datos.Cantidad, datos.Prioridad, original.Datos.UidTriage);
            return RegistrarSolicitud(modulo, adicional, folioOriginal);
        }
    }

    public EstadoSolicitud? Consultar(string modulo, string folio)
    {
        lock (puerta)
        {
            return porFolio.TryGetValue(folio, out var solicitud) && solicitud.Modulo == modulo
                ? solicitud.Estado with
                {
                    Entregas = entregasPorFolio.Values.Where(entrega => entrega.FolioSolicitud == folio).ToArray()
                }
                : null;
        }
    }

    private Registro<EstadoSolicitud> RegistrarSolicitud(string modulo, DatosSolicitud datos, string? folioOriginal)
    {
        var origen = (modulo, datos.UidSolicitudOrigen);
        if (porOrigen.TryGetValue(origen, out var previa))
        {
            var estado = previa.Datos == datos && previa.Estado.FolioOriginal == folioOriginal
                ? EstadoRegistro.Existente
                : EstadoRegistro.Conflicto;
            return new(estado, previa.Estado);
        }

        ValidarComponenteDemo(datos.Componente);
        var folio = $"SOL-{Guid.NewGuid():N}";
        var nueva = new EstadoSolicitud(folio, "recibida", datos.Cantidad, 0, 0, datos.Cantidad, 0, folioOriginal);
        var registrada = new SolicitudRegistrada(modulo, datos, nueva);
        porOrigen.Add(origen, registrada);
        porFolio.Add(folio, registrada);
        return new(EstadoRegistro.Creado, nueva);
    }

    private SolicitudRegistrada BuscarSolicitud(string folio) => porFolio.TryGetValue(folio, out var solicitud)
        ? solicitud
        : throw new RecursoNoEncontrado("La solicitud no existe.");

    private sealed class SolicitudRegistrada(string modulo, DatosSolicitud datos, EstadoSolicitud estado)
    {
        public string Modulo { get; } = modulo;
        public DatosSolicitud Datos { get; } = datos;
        public EstadoSolicitud Estado { get; private set; } = estado;

        public EstadoSolicitud ActualizarSaldo(int cambioReservadas, int nuevasEntregas)
        {
            var pendientes = Estado.PendientesDeEntrega - nuevasEntregas;
            Estado = Estado with
            {
                Estado = pendientes == 0 ? "entregada" : "en_atencion",
                Reservadas = Estado.Reservadas + cambioReservadas,
                Entregadas = Estado.Entregadas + nuevasEntregas,
                PendientesDeEntrega = pendientes
            };
            return Estado;
        }
    }
}
