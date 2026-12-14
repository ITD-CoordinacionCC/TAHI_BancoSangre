using MediatR;
using TAHI_BancoSangre.Dominio.Inventario;

namespace TAHI_BancoSangre.Aplicacion.Inventario;

public interface IIngresoUnidadPersistente
{
    Task<UnidadInventario> RegistrarAsync(DatosIngresoUnidad datos, CancellationToken token);
}

public sealed record DatosIngresoUnidad(Guid Uid, Guid DonacionUid, string Numero, string Componente,
    string Variante, string VersionPolitica, Guid UbicacionUid, DateTimeOffset Caducidad);

public sealed record IngresarUnidadSql(Guid Uid, Guid DonacionUid, string? Numero, string? Componente,
    string? Variante, string? VersionPolitica, Guid UbicacionUid, DateTimeOffset Caducidad)
    : IRequest<UnidadInventario>;

public sealed class IngresarUnidadSqlHandler(IIngresoUnidadPersistente inventario, TimeProvider reloj)
    : IRequestHandler<IngresarUnidadSql, UnidadInventario>
{
    public Task<UnidadInventario> Handle(IngresarUnidadSql request, CancellationToken cancellationToken)
    {
        if (request.Caducidad <= reloj.GetUtcNow())
            throw new EntradaInvalida("caducidad", "Indica una caducidad futura.");
        var datos = new DatosIngresoUnidad(Entrada.Uid(request.Uid, "uid"),
            Entrada.Uid(request.DonacionUid, "donacionUid"), Entrada.Codigo(request.Numero, "numero", 60),
            Entrada.Codigo(request.Componente, "componente", 40), Entrada.Codigo(request.Variante, "variante", 60),
            Entrada.Codigo(request.VersionPolitica, "versionPolitica", 30),
            Entrada.Uid(request.UbicacionUid, "ubicacionUid"), request.Caducidad);
        return inventario.RegistrarAsync(datos, cancellationToken);
    }
}
