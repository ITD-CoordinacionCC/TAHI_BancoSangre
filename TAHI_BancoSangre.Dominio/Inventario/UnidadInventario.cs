namespace TAHI_BancoSangre.Dominio.Inventario;

public enum EstadoUnidad
{
    Disponible,
    Reservada,
    Bloqueada,
    PendienteLiberacion
}

public sealed record UnidadInventario(Guid Uid, string Componente, EstadoUnidad Estado,
    string? Ubicacion = null, DateTimeOffset? Caducidad = null);
