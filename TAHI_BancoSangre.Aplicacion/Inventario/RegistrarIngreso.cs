using MediatR;
using TAHI_BancoSangre.Dominio.Inventario;

namespace TAHI_BancoSangre.Aplicacion.Inventario;

public interface IInventarioEscritura
{
    bool RegistrarIngreso(UnidadInventario unidad);
}

public sealed record RegistrarIngreso(Guid Uid, string? Componente, string? Ubicacion, DateTimeOffset? Caducidad,
    string? Grupo = null, string? Rh = null)
    : IRequest<UnidadInventario?>;

public sealed class RegistrarIngresoHandler(IInventarioEscritura inventario)
    : IRequestHandler<RegistrarIngreso, UnidadInventario?>
{
    public Task<UnidadInventario?> Handle(RegistrarIngreso request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var uid = Entrada.Uid(request.Uid, "uid");
        var componente = Entrada.Texto(request.Componente, "componente").ToUpperInvariant();
        var ubicacion = Entrada.Texto(request.Ubicacion, "ubicacion");
        var caducidad = request.Caducidad is null || request.Caducidad == default(DateTimeOffset)
            ? throw new EntradaInvalida("caducidad", "Indica la fecha de caducidad.")
            : request.Caducidad.Value;
        var unidad = new UnidadInventario(uid, componente, EstadoUnidad.PendienteLiberacion, ubicacion,
            caducidad.ToUniversalTime(), Entrada.Grupo(request.Grupo), Entrada.Rh(request.Rh));
        return Task.FromResult(inventario.RegistrarIngreso(unidad) ? unidad : null);
    }
}
