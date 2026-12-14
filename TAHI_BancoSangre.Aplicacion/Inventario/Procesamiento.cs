using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Inventario;

public interface IProcesamiento
{
    Task<Guid> ProcesarAsync(ComponenteProcesado datos, CancellationToken token);
    Task<IReadOnlyList<Guid>> BloquearAsync(Guid unidad, string codigo, string motivo, CancellationToken token);
    Task LiberarAsync(Guid unidad, Guid revision, CancellationToken token);
}

public sealed record ComponenteProcesado(Guid OrigenUid, string Numero, string Componente,
    string Variante, string VersionPolitica, Guid UbicacionUid, DateTimeOffset Caducidad);
public sealed record ProcesarComponente(Guid OrigenUid, string? Numero, string? Componente, string? Variante,
    string? VersionPolitica, Guid UbicacionUid, DateTimeOffset Caducidad) : IRequest<Guid>;
public sealed record BloquearComponente(Guid Unidad, string? Codigo, string? Motivo) : IRequest<IReadOnlyList<Guid>>;
public sealed record LiberarComponente(Guid Unidad, Guid Revision) : IRequest;

public sealed class ProcesarComponenteHandler(IProcesamiento inventario, TimeProvider reloj)
    : IRequestHandler<ProcesarComponente, Guid>
{
    public Task<Guid> Handle(ProcesarComponente request, CancellationToken cancellationToken)
    {
        if (request.Caducidad <= reloj.GetUtcNow())
        {
            throw new EntradaInvalida("caducidad", "Indica una caducidad futura.");
        }
        var datos = new ComponenteProcesado(Entrada.Uid(request.OrigenUid, "origenUid"),
            Entrada.Codigo(request.Numero, "numero", 60), Entrada.Codigo(request.Componente, "componente", 40),
            Entrada.Codigo(request.Variante, "variante", 60), Entrada.Codigo(request.VersionPolitica, "versionPolitica", 30),
            Entrada.Uid(request.UbicacionUid, "ubicacionUid"), request.Caducidad);
        return inventario.ProcesarAsync(datos, cancellationToken);
    }
}

public sealed class BloquearComponenteHandler(IProcesamiento inventario)
    : IRequestHandler<BloquearComponente, IReadOnlyList<Guid>>
{
    public Task<IReadOnlyList<Guid>> Handle(BloquearComponente request, CancellationToken cancellationToken) =>
        inventario.BloquearAsync(Entrada.Uid(request.Unidad, "unidad"),
            Entrada.Codigo(request.Codigo, "codigo", 40), Entrada.Texto(request.Motivo, "motivo", 500), cancellationToken);
}

public sealed class LiberarComponenteHandler(IProcesamiento inventario) : IRequestHandler<LiberarComponente>
{
    public Task Handle(LiberarComponente request, CancellationToken cancellationToken) =>
        inventario.LiberarAsync(Entrada.Uid(request.Unidad, "unidad"), Entrada.Uid(request.Revision, "revisionUid"),
            cancellationToken);
}
