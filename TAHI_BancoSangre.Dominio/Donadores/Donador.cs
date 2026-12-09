namespace TAHI_BancoSangre.Dominio.Donadores;

public sealed record Donador(Guid Uid, string Referencia, string Nombre);

public sealed record EventoDonador(string Tipo, DateTimeOffset Fecha, string Detalle);

public sealed record HistorialDonador(Donador Donador, IReadOnlyList<EventoDonador> Eventos);
