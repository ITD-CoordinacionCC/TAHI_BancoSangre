using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Inventario;

public sealed record TrasladarUnidad(Guid UnidadUid, Guid UbicacionOrigenUid, Guid UbicacionDestinoUid,
    Guid OperacionUid, string? Motivo) : IRequest;
public sealed record DarBajaUnidad(Guid UnidadUid, Guid OperacionUid, string? Motivo, string? Destino) : IRequest;
public sealed record ConciliarInventario(Guid UbicacionUid, Guid OperacionUid, Guid[]? UnidadesObservadas,
    string? Motivo) : IRequest<ConciliacionInventario>;
public sealed record ConsultarAlertasCaducidad(int Horas = 24) : IRequest<IReadOnlyList<AlertaCaducidad>>;
public sealed record ConsultarTrazabilidadUnidad(Guid UnidadUid) : IRequest<TrazabilidadUnidad>;

public sealed record AlertaCaducidad(Guid UnidadUid, string Componente, string Estado, DateTimeOffset CaducidadUtc);
public sealed record ConciliacionInventario(Guid OperacionUid, Guid UbicacionUid,
    IReadOnlyList<Guid> Faltantes, IReadOnlyList<Guid> Sobrantes);
public sealed record MovimientoUnidad(string Tipo, DateTimeOffset FechaUtc, Guid ResponsableUid,
    Guid? OrigenUid, Guid DestinoUid, string? Motivo);
public sealed record DestinoUnidad(Guid EntregaUid, string Folio, string? Destino, DateTimeOffset FechaUtc);
public sealed record TrazabilidadUnidad(Guid UnidadUid, Guid? DonacionUid, string Estado,
    IReadOnlyList<MovimientoUnidad> Movimientos, IReadOnlyList<DestinoUnidad> Destinos);

public interface IControlInventario
{
    Task TrasladarAsync(TrasladarUnidad datos, CancellationToken token);
    Task DarBajaAsync(DarBajaUnidad datos, CancellationToken token);
    Task<ConciliacionInventario> ConciliarAsync(ConciliarInventario datos, CancellationToken token);
    Task<IReadOnlyList<AlertaCaducidad>> AlertasAsync(DateTimeOffset ahora, DateTimeOffset hasta, CancellationToken token);
    Task<TrazabilidadUnidad> TrazarAsync(Guid unidadUid, CancellationToken token);
}

public sealed class TrasladarUnidadHandler(IControlInventario inventario) : IRequestHandler<TrasladarUnidad>
{
    public Task Handle(TrasladarUnidad datos, CancellationToken token)
    {
        Entrada.Uid(datos.UnidadUid, "unidadUid");
        Entrada.Uid(datos.OperacionUid, "operacionUid");
        Entrada.Uid(datos.UbicacionOrigenUid, "ubicacionOrigenUid");
        Entrada.Uid(datos.UbicacionDestinoUid, "ubicacionDestinoUid");
        if (datos.UbicacionOrigenUid == datos.UbicacionDestinoUid)
            throw new EntradaInvalida("ubicacionDestinoUid", "El destino debe ser distinto del origen.");
        return inventario.TrasladarAsync(datos with { Motivo = Entrada.Texto(datos.Motivo, "motivo", 500) }, token);
    }
}

public sealed class DarBajaUnidadHandler(IControlInventario inventario) : IRequestHandler<DarBajaUnidad>
{
    public Task Handle(DarBajaUnidad datos, CancellationToken token)
    {
        Entrada.Uid(datos.UnidadUid, "unidadUid");
        Entrada.Uid(datos.OperacionUid, "operacionUid");
        return inventario.DarBajaAsync(datos with
        {
            Motivo = Entrada.Texto(datos.Motivo, "motivo", 500),
            Destino = Entrada.Texto(datos.Destino, "destino", 120)
        }, token);
    }
}

public sealed class ConciliarInventarioHandler(IControlInventario inventario)
    : IRequestHandler<ConciliarInventario, ConciliacionInventario>
{
    public Task<ConciliacionInventario> Handle(ConciliarInventario datos, CancellationToken token)
    {
        Entrada.Uid(datos.UbicacionUid, "ubicacionUid");
        Entrada.Uid(datos.OperacionUid, "operacionUid");
        if (datos.UnidadesObservadas is not { Length: <= 500 } unidades ||
            unidades.Contains(Guid.Empty) || unidades.Distinct().Count() != unidades.Length)
            throw new EntradaInvalida("unidadesObservadas", "Envía hasta 500 UID distintos. Usa una lista vacía para un conteo físico en cero.");
        return inventario.ConciliarAsync(datos with
        {
            Motivo = Entrada.Texto(datos.Motivo, "motivo", 500),
            UnidadesObservadas = unidades.Order().ToArray()
        }, token);
    }
}

public sealed class ConsultarAlertasCaducidadHandler(IControlInventario inventario, TimeProvider reloj)
    : IRequestHandler<ConsultarAlertasCaducidad, IReadOnlyList<AlertaCaducidad>>
{
    public Task<IReadOnlyList<AlertaCaducidad>> Handle(ConsultarAlertasCaducidad datos, CancellationToken token)
    {
        if (datos.Horas is < 1 or > 720)
            throw new EntradaInvalida("horas", "Usa un horizonte de 1 a 720 horas.");
        var ahora = reloj.GetUtcNow();
        return inventario.AlertasAsync(ahora, ahora.AddHours(datos.Horas), token);
    }
}

public sealed class ConsultarTrazabilidadUnidadHandler(IControlInventario inventario)
    : IRequestHandler<ConsultarTrazabilidadUnidad, TrazabilidadUnidad>
{
    public Task<TrazabilidadUnidad> Handle(ConsultarTrazabilidadUnidad datos, CancellationToken token) =>
        inventario.TrazarAsync(Entrada.Uid(datos.UnidadUid, "unidadUid"), token);
}
