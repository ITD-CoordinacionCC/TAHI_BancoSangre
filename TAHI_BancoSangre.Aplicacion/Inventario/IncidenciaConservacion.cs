using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Inventario;

public interface IIncidenciasConservacion
{
    Task RegistrarAsync(IncidenciaConservacion datos, CancellationToken token);
    Task RegistrarObservacionAsync(ObservacionContingencia datos, CancellationToken token);
    Task<DetalleIncidenciaConservacion?> ConsultarAsync(Guid uid, CancellationToken token);
}

public sealed record IncidenciaConservacion(Guid Uid, Guid EquipoUid, string Tipo,
    string Descripcion, IReadOnlyList<Guid> Unidades);
public sealed record RegistrarIncidenciaConservacion(Guid Uid, Guid EquipoUid, string? Tipo,
    string? Descripcion, Guid[]? Unidades) : IRequest;
public sealed record ObservacionContingencia(Guid IncidenciaUid, Guid OperacionUid, string EstadoRespaldo,
    bool EquipoRecuperado, string Notas);
public sealed record RegistrarObservacionContingencia(Guid IncidenciaUid, Guid OperacionUid, string? EstadoRespaldo,
    bool? EquipoRecuperado, string? Notas) : IRequest;
public sealed record UnidadIncidencia(Guid UnidadUid, string EstadoEvaluacion, bool BloqueoActivo);
public sealed record RegistroContingencia(Guid OperacionUid, string EstadoRespaldo, bool EquipoRecuperado,
    string Notas, DateTime RegistradoEnUtc, Guid ResponsableUid);
public sealed record DetalleIncidenciaConservacion(Guid Uid, Guid EquipoUid, string Tipo, string Descripcion,
    DateTime InicioUtc, Guid ResponsableUid, IReadOnlyList<UnidadIncidencia> Unidades,
    IReadOnlyList<RegistroContingencia> Observaciones);
public sealed record ConsultarIncidenciaConservacion(Guid Uid) : IRequest<DetalleIncidenciaConservacion?>;

public sealed class ConsultarIncidenciaConservacionHandler(IIncidenciasConservacion incidencias)
    : IRequestHandler<ConsultarIncidenciaConservacion, DetalleIncidenciaConservacion?>
{
    public Task<DetalleIncidenciaConservacion?> Handle(ConsultarIncidenciaConservacion request, CancellationToken token) =>
        incidencias.ConsultarAsync(Entrada.Uid(request.Uid, "uid"), token);
}

public sealed class RegistrarIncidenciaConservacionHandler(IIncidenciasConservacion incidencias)
    : IRequestHandler<RegistrarIncidenciaConservacion>
{
    public Task Handle(RegistrarIncidenciaConservacion request, CancellationToken token)
    {
        var tipo = Entrada.Codigo(request.Tipo, "tipo", 30);
        if (tipo is not ("TEMPERATURE" or "POWER_FAILURE" or "EQUIPMENT_FAILURE" or "SENSOR_FAILURE" or "OTHER"))
            throw new EntradaInvalida("tipo", "Indica un tipo de incidencia admitido.");
        if (request.Unidades is null || request.Unidades.Length == 0 || request.Unidades.Length > 100
            || request.Unidades.Any(x => x == Guid.Empty) || request.Unidades.Distinct().Count() != request.Unidades.Length)
            throw new EntradaInvalida("unidades", "Indica entre 1 y 100 unidades distintas con UID válido.");
        return incidencias.RegistrarAsync(new(Entrada.Uid(request.Uid, "uid"),
            Entrada.Uid(request.EquipoUid, "equipoUid"), tipo,
            Entrada.Texto(request.Descripcion, "descripcion", 500), request.Unidades), token);
    }
}

public sealed class RegistrarObservacionContingenciaHandler(IIncidenciasConservacion incidencias)
    : IRequestHandler<RegistrarObservacionContingencia>
{
    public Task Handle(RegistrarObservacionContingencia request, CancellationToken token)
    {
        var estado = Entrada.Codigo(request.EstadoRespaldo, "estadoRespaldo", 20);
        if (estado is not ("ACTIVE" or "FAILED" or "UNKNOWN"))
            throw new EntradaInvalida("estadoRespaldo", "Usa ACTIVE, FAILED o UNKNOWN.");
        if (request.EquipoRecuperado is null)
            throw new EntradaInvalida("equipoRecuperado", "Indica si se recuperó el equipo.");
        return incidencias.RegistrarObservacionAsync(new(Entrada.Uid(request.IncidenciaUid, "incidenciaUid"),
            Entrada.Uid(request.OperacionUid, "operacionUid"), estado, request.EquipoRecuperado.Value,
            Entrada.Texto(request.Notas, "notas", 500)), token);
    }
}
