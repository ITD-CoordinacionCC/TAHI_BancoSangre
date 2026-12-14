namespace TAHI_BancoSangre.Aplicacion.Almacen;

// La petición debe guardarse antes del envío y reutilizarse sin cambios en cada reintento.
public interface IEnvioRequisicionAlmacen
{
    Task<ResultadoEnvioRequisicion> EnviarAsync(byte[] peticionGuardada, CancellationToken token);
}

public enum EstadoEnvioRequisicion { Registrada, PendienteConfirmacion, RequiereRevision }

public sealed record ResultadoEnvioRequisicion(
    EstadoEnvioRequisicion Estado, Guid? Id = null, string? Folio = null, int? CodigoHttp = null);
