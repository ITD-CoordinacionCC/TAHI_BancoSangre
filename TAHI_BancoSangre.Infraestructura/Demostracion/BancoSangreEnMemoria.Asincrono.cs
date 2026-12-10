using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Solicitudes;
using TAHI_BancoSangre.Aplicacion.Suministro;
using TAHI_BancoSangre.Aplicacion.Inventario;
using TAHI_BancoSangre.Dominio.Inventario;

namespace TAHI_BancoSangre.Infraestructura.Demostracion;

public sealed partial class BancoSangreEnMemoria
{
    Task<IReadOnlyList<UnidadInventario>> IInventarioLectura.ConsultarAsync(string? componente,
        EstadoUnidad? estado, CancellationToken token) => Task.FromResult(Consultar(componente, estado));

    Task<Registro<EstadoSolicitud>> ISolicitudes.RegistrarAsync(string modulo, DatosSolicitud datos, CancellationToken token) =>
        Task.FromResult(Registrar(modulo, datos));

    Task<Registro<EstadoSolicitud>> ISolicitudes.RegistrarAdicionalAsync(string modulo, string folioOriginal, DatosAdicional datos, CancellationToken token) =>
        Task.FromResult(RegistrarAdicional(modulo, folioOriginal, datos));

    Task<EstadoSolicitud?> ISolicitudes.ConsultarAsync(string modulo, string folio, CancellationToken token) =>
        Task.FromResult(Consultar(modulo, folio));

    Task<Disponibilidad> ISuministro.ConsultarDisponibilidadAsync(string componente, string? grupo, string? rh, CancellationToken token) =>
        Task.FromResult(ConsultarDisponibilidad(componente, grupo, rh));

    Task<LiberacionUnidad> ISuministro.LiberarAsync(Guid unidadUid, string responsable, CancellationToken token) =>
        Task.FromResult(Liberar(unidadUid, responsable));

    Task<BloqueoUnidad> ISuministro.BloquearAsync(Guid unidadUid, string motivo, CancellationToken token) =>
        Task.FromResult(Bloquear(unidadUid, motivo));

    Task<ResultadoCruce> ISuministro.RegistrarCruceAsync(string folio, Guid unidadUid, ResultadoCruce resultado, CancellationToken token) =>
        Task.FromResult(RegistrarCruce(folio, unidadUid, resultado));

    Task<EstadoSolicitud> ISuministro.ReservarAsync(string folio, Guid unidadUid, CancellationToken token) =>
        Task.FromResult(Reservar(folio, unidadUid));

    Task<EstadoSolicitud> ISuministro.CerrarReservaAsync(string folio, Guid unidadUid, CancellationToken token) =>
        Task.FromResult(CerrarReserva(folio, unidadUid));

    Task<Registro<EntregaSuministro>> ISuministro.EntregarAsync(string folio, Guid uidOperacion, IReadOnlyList<Guid> unidades, CancellationToken token) =>
        Task.FromResult(Entregar(folio, uidOperacion, unidades));

    Task<EntregaSuministro?> ISuministro.ConsultarEntregaAsync(string modulo, string folioEntrega, CancellationToken token) =>
        Task.FromResult(ConsultarEntrega(modulo, folioEntrega));
}
