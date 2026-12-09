namespace TAHI_BancoSangre.Dominio.Inventario;

public enum EstadoUnidad
{
    Disponible,
    Reservada,
    Bloqueada
}

public sealed record UnidadInventario(Guid Uid, string Componente, EstadoUnidad Estado);
