using MediatR;
using System.Text.Json.Serialization;

namespace TAHI_BancoSangre.Aplicacion.Suministro;

public interface IHemovigilancia
{
    Task<Registro<Guid>> ReportarAsync(ReporteAdverso datos, CancellationToken token);
    Task<Guid> SeguirAsync(SeguimientoAdverso datos, CancellationToken token);
    Task CerrarAsync(Guid reporte, string resolucion, CancellationToken token);
}

public sealed record ReporteAdverso(string Modulo, Guid OrigenUid, Guid? SolicitudUid, Guid? PacienteUid,
    string Tipo, string Descripcion, Guid[] Unidades,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? EntregaUid = null);
public sealed record SeguimientoAdverso(Guid ReporteUid, string Hallazgos, string Acciones, bool Pendiente, Guid[] Unidades);

public sealed record ReportarEventoAdverso(string Modulo, Guid OrigenUid, Guid? SolicitudUid, Guid? PacienteUid,
    string? Tipo, string? Descripcion, Guid[]? Unidades, string? FolioEntrega = null, string? FolioSolicitud = null)
    : IRequest<Registro<Guid>>;
public sealed record RegistrarSeguimientoAdverso(Guid ReporteUid, string? Hallazgos, string? Acciones,
    bool Pendiente, Guid[]? Unidades) : IRequest<Guid>;
public sealed record CerrarEventoAdverso(Guid ReporteUid, string? Resolucion) : IRequest;

public sealed class ReportarEventoAdversoHandler(IHemovigilancia reportes)
    : IRequestHandler<ReportarEventoAdverso, Registro<Guid>>
{
    public Task<Registro<Guid>> Handle(ReportarEventoAdverso request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var modulo = request.Modulo switch
        {
            "urgencias" => "URGENCIAS",
            "quirofano" => "QUIROFANO",
            "piso-hospitalario" => "PISO_HOSPITALARIO",
            _ => throw new EntradaInvalida("modulo", "El servicio emisor no está habilitado.")
        };
        var origen = Entrada.Uid(request.OrigenUid, "origenUid");
        var solicitud = request.SolicitudUid is { } s ? Entrada.Uid(s, "solicitudUid") : (Guid?)null;
        if (request.FolioSolicitud is { } referencia)
        {
            var folio = Entrada.Texto(referencia, "folioSolicitud");
            if (!folio.StartsWith("SOL-", StringComparison.OrdinalIgnoreCase)
                || !Guid.TryParseExact(folio[4..], "N", out var uid) || uid == Guid.Empty
                || (solicitud is { } previa && previa != uid))
                throw new EntradaInvalida("folioSolicitud", "Indica un folio de solicitud válido y consistente.");
            solicitud = uid;
        }
        var entrega = request.FolioEntrega is { } folioEntrega ? FolioEntrega.Leer(folioEntrega) : (Guid?)null;
        var paciente = request.PacienteUid is { } p ? Entrada.Uid(p, "pacienteUid") : (Guid?)null;
        var unidades = ValidarUnidades(request.Unidades);
        var tipo = Entrada.Codigo(request.Tipo, "tipo", 40);
        var descripcion = Entrada.Texto(request.Descripcion, "descripcion", 2000);
        return reportes.ReportarAsync(new ReporteAdverso(modulo, origen, solicitud, paciente,
            tipo, descripcion, unidades, entrega), cancellationToken);
    }

    internal static Guid[] ValidarUnidades(Guid[]? unidades)
    {
        unidades ??= [];
        if (unidades.Length > 50 || unidades.Contains(Guid.Empty) || unidades.Distinct().Count() != unidades.Length)
            throw new EntradaInvalida("unidades", "Indica hasta 50 UIDs de unidad válidos y distintos.");
        return unidades.Order().ToArray();
    }
}

public sealed class RegistrarSeguimientoAdversoHandler(IHemovigilancia reportes)
    : IRequestHandler<RegistrarSeguimientoAdverso, Guid>
{
    public Task<Guid> Handle(RegistrarSeguimientoAdverso request, CancellationToken cancellationToken)
    {
        var datos = new SeguimientoAdverso(Entrada.Uid(request.ReporteUid, "reporteUid"),
            Entrada.Texto(request.Hallazgos, "hallazgos", 2000), Entrada.Texto(request.Acciones, "acciones", 2000),
            request.Pendiente, ReportarEventoAdversoHandler.ValidarUnidades(request.Unidades));
        return reportes.SeguirAsync(datos, cancellationToken);
    }
}

public sealed class CerrarEventoAdversoHandler(IHemovigilancia reportes) : IRequestHandler<CerrarEventoAdverso>
{
    public Task Handle(CerrarEventoAdverso request, CancellationToken cancellationToken) =>
        reportes.CerrarAsync(Entrada.Uid(request.ReporteUid, "reporteUid"),
            Entrada.Texto(request.Resolucion, "resolucion", 2000), cancellationToken);
}
