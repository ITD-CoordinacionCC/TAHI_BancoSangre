using MediatR;
using TAHI_BancoSangre.Dominio.Inventario;

namespace TAHI_BancoSangre.Aplicacion.Inventario;

public sealed record ResumenInventario(int Disponibles, int Reservadas, int Bloqueadas);
public sealed record InventarioInterno(ResumenInventario Conteo, IReadOnlyList<UnidadInventario> Unidades);

public interface IInventarioLectura
{
    IReadOnlyList<UnidadInventario> Consultar(string? componente, EstadoUnidad? estado);
}

public sealed record ConsultarInventario(string? Componente, string? Estado) : IRequest<InventarioInterno>;

public sealed class ConsultarInventarioHandler(IInventarioLectura inventario)
    : IRequestHandler<ConsultarInventario, InventarioInterno>
{
    public Task<InventarioInterno> Handle(ConsultarInventario request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var componente = request.Componente is null ? null : Entrada.Texto(request.Componente, "componente");
        var estado = request.Estado?.Trim().ToLowerInvariant() switch
        {
            "disponible" => EstadoUnidad.Disponible,
            "reservada" => EstadoUnidad.Reservada,
            "bloqueada" => EstadoUnidad.Bloqueada,
            "pendienteliberacion" => EstadoUnidad.PendienteLiberacion,
            "entregada" => EstadoUnidad.Entregada,
            null => (EstadoUnidad?)null,
            _ => throw new EntradaInvalida("estado", "Usa disponible, reservada, bloqueada, pendienteLiberacion o entregada.")
        };

        var unidades = inventario.Consultar(componente, estado);
        var conteo = new ResumenInventario(
            unidades.Count(unidad => unidad.Estado == EstadoUnidad.Disponible),
            unidades.Count(unidad => unidad.Estado == EstadoUnidad.Reservada),
            unidades.Count(unidad => unidad.Estado == EstadoUnidad.Bloqueada));
        return Task.FromResult(new InventarioInterno(conteo, unidades));
    }
}
