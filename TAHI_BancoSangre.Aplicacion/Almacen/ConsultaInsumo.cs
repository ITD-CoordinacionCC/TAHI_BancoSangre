namespace TAHI_BancoSangre.Aplicacion.Almacen;

// Contrato provisional; la ruta y autenticación deben confirmarse con Almacén.
public interface IConsultaInsumoAlmacen
{
    Task<ResultadoConsultaInsumo> ConsultarAsync(string clave, CancellationToken token);
}

public enum EstadoConsultaInsumo { Confirmada, NoEncontrada, SinCoincidencias, SinAcceso, Indisponible }
public sealed record ResultadoConsultaInsumo(EstadoConsultaInsumo Estado, decimal? Disponibles = null,
    string? UnidadMedida = null);
