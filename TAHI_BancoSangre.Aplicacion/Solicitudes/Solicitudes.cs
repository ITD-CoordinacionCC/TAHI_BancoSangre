using MediatR;
using System.Text.Json.Serialization;

namespace TAHI_BancoSangre.Aplicacion.Solicitudes;

public sealed record NuevaSolicitud(
    Guid UidSolicitudOrigen,
    Guid UidPaciente,
    string? Componente,
    int Cantidad,
    string? Prioridad,
    Guid? UidTriage = null);

public sealed record DatosSolicitud(
    Guid UidSolicitudOrigen,
    Guid UidPaciente,
    string Componente,
    int Cantidad,
    string Prioridad,
    Guid? UidTriage);

public sealed record NuevaSolicitudAdicional(Guid UidSolicitudOrigen, string? Componente, int Cantidad, string? Prioridad);
public sealed record DatosAdicional(Guid UidSolicitudOrigen, string Componente, int Cantidad, string Prioridad);

public sealed record EstadoSolicitud(
    string Folio,
    string Estado,
    int Solicitadas,
    int Reservadas,
    int Entregadas,
    int PendientesDeEntrega,
    int Canceladas,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FolioOriginal = null);

public interface ISolicitudes
{
    Registro<EstadoSolicitud> Registrar(string modulo, DatosSolicitud datos);
    Registro<EstadoSolicitud> RegistrarAdicional(string modulo, string folioOriginal, DatosAdicional datos);
    EstadoSolicitud? Consultar(string modulo, string folio);
}

public sealed record RecibirSolicitud(string Modulo, NuevaSolicitud Datos) : IRequest<Registro<EstadoSolicitud>>;
public sealed record RecibirAdicional(string Modulo, string FolioOriginal, NuevaSolicitudAdicional Datos)
    : IRequest<Registro<EstadoSolicitud>>;
public sealed record ConsultarSolicitud(string Modulo, string Folio) : IRequest<EstadoSolicitud?>;

public sealed class RecibirSolicitudHandler(ISolicitudes solicitudes)
    : IRequestHandler<RecibirSolicitud, Registro<EstadoSolicitud>>
{
    public Task<Registro<EstadoSolicitud>> Handle(RecibirSolicitud request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var datos = request.Datos;
        var cantidad = Entrada.CantidadPositiva(datos.Cantidad);

        var solicitud = new DatosSolicitud(
            Entrada.Uid(datos.UidSolicitudOrigen, "uidSolicitudOrigen"),
            Entrada.Uid(datos.UidPaciente, "uidPaciente"),
            Entrada.Texto(datos.Componente, "componente").ToUpperInvariant(),
            cantidad,
            Entrada.Texto(datos.Prioridad, "prioridad").ToUpperInvariant(),
            datos.UidTriage is null ? null : Entrada.Uid(datos.UidTriage.Value, "uidTriage"));
        return Task.FromResult(solicitudes.Registrar(request.Modulo, solicitud));
    }
}

public sealed class RecibirAdicionalHandler(ISolicitudes solicitudes)
    : IRequestHandler<RecibirAdicional, Registro<EstadoSolicitud>>
{
    public Task<Registro<EstadoSolicitud>> Handle(RecibirAdicional request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var datos = request.Datos;
        var solicitud = new DatosAdicional(
            Entrada.Uid(datos.UidSolicitudOrigen, "uidSolicitudOrigen"),
            Entrada.Texto(datos.Componente, "componente").ToUpperInvariant(),
            Entrada.CantidadPositiva(datos.Cantidad),
            Entrada.Texto(datos.Prioridad, "prioridad").ToUpperInvariant());
        return Task.FromResult(solicitudes.RegistrarAdicional(request.Modulo,
            Entrada.Texto(request.FolioOriginal, "folio"), solicitud));
    }
}

public sealed class ConsultarSolicitudHandler(ISolicitudes solicitudes)
    : IRequestHandler<ConsultarSolicitud, EstadoSolicitud?>
{
    public Task<EstadoSolicitud?> Handle(ConsultarSolicitud request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var folio = Entrada.Texto(request.Folio, "folio");
        return Task.FromResult(solicitudes.Consultar(request.Modulo, folio));
    }
}
