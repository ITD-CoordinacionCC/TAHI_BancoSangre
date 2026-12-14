using System.Text.Json.Serialization;

namespace TAHI_BancoSangre.Dominio.Inventario;

public enum EstadoUnidad
{
    Disponible,
    Reservada,
    Bloqueada,
    PendienteLiberacion,
    Entregada
}

public sealed record UnidadInventario(Guid Uid, string Componente, EstadoUnidad Estado,
    string? Ubicacion = null, DateTimeOffset? Caducidad = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Grupo = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Rh = null)
{
    public bool EstaVigente(DateTimeOffset instante) => Caducidad > instante;
}
