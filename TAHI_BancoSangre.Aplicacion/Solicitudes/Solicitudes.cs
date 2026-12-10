using MediatR;
using System.Text.Json.Serialization;
using TAHI_BancoSangre.Aplicacion.Suministro;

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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FolioOriginal = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<EntregaSuministro>? Entregas { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Motivo { get; init; }
}

public interface ISolicitudes
{
    Task<Registro<EstadoSolicitud>> RegistrarAsync(string modulo, DatosSolicitud datos, CancellationToken token);
    Task<Registro<EstadoSolicitud>> RegistrarAdicionalAsync(string modulo, string folioOriginal, DatosAdicional datos, CancellationToken token);
    Task<EstadoSolicitud?> ConsultarAsync(string modulo, string folio, CancellationToken token);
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
            PrioridadSolicitud.Validar(datos.Prioridad),
            datos.UidTriage is null ? null : Entrada.Uid(datos.UidTriage.Value, "uidTriage"));
        return solicitudes.RegistrarAsync(request.Modulo, solicitud, cancellationToken);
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
            PrioridadSolicitud.Validar(datos.Prioridad));
        return solicitudes.RegistrarAdicionalAsync(request.Modulo,
            Entrada.Texto(request.FolioOriginal, "folio"), solicitud, cancellationToken);
    }
}

internal static class PrioridadSolicitud
{
    public static string Validar(string? entrada)
    {
        var prioridad = Entrada.Texto(entrada, "prioridad").ToUpperInvariant();
        return prioridad is "NORMAL" or "URGENTE"
            ? prioridad
            : throw new EntradaInvalida("prioridad", "Usa NORMAL o URGENTE.");
    }
}

public sealed class ConsultarSolicitudHandler(ISolicitudes solicitudes)
    : IRequestHandler<ConsultarSolicitud, EstadoSolicitud?>
{
    public Task<EstadoSolicitud?> Handle(ConsultarSolicitud request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var folio = Entrada.Texto(request.Folio, "folio");
        return solicitudes.ConsultarAsync(request.Modulo, folio, cancellationToken);
    }
}
