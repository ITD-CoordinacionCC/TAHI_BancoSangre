using System.Text;
using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Almacen;

public enum EstadoRequisicion { PendienteConfirmacion, Registrada, RequiereRevision }
public sealed record AcuseRequisicion(Guid BorradorId, EstadoRequisicion Estado, Guid? AlmacenId, string? Folio);
public sealed record EnvioRequisicionPreparado(AcuseRequisicion Acuse, string PeticionGuardada);

public interface IConfirmacionesRequisicion
{
    // Esta operación confirma el borrador y congela su petición en una transacción antes de cualquier envío.
    Task<EnvioRequisicionPreparado> PrepararAsync(Guid borradorId, CancellationToken cancellationToken);
    Task<AcuseRequisicion> RegistrarResultadoAsync(Guid borradorId, ResultadoEnvioRequisicion resultado,
        CancellationToken cancellationToken);
}

public sealed record ConfirmarRequisicion(Guid BorradorId) : IRequest<AcuseRequisicion>;

public sealed class ConfirmarRequisicionHandler(IConfirmacionesRequisicion persistencia, IEnvioRequisicionAlmacen envio)
    : IRequestHandler<ConfirmarRequisicion, AcuseRequisicion>
{
    public async Task<AcuseRequisicion> Handle(ConfirmarRequisicion request, CancellationToken cancellationToken)
    {
        var uid = Entrada.Uid(request.BorradorId, "borradorId");
        var preparada = await persistencia.PrepararAsync(uid, cancellationToken);
        if (preparada.Acuse.Estado != EstadoRequisicion.PendienteConfirmacion)
            return preparada.Acuse;

        // Si se interrumpe el proceso después de enviar, la petición congelada queda pendiente y se reutiliza.
        var resultado = await envio.EnviarAsync(Encoding.UTF8.GetBytes(preparada.PeticionGuardada), cancellationToken);
        if (resultado.Estado == EstadoEnvioRequisicion.Registrada &&
            (resultado.Id is null || resultado.Id == Guid.Empty || string.IsNullOrWhiteSpace(resultado.Folio) || resultado.Folio.Length > 60))
            resultado = new(EstadoEnvioRequisicion.PendienteConfirmacion, CodigoHttp: resultado.CodigoHttp);
        else if (resultado.Estado != EstadoEnvioRequisicion.Registrada)
            resultado = new(resultado.Estado, CodigoHttp: resultado.CodigoHttp);
        return await persistencia.RegistrarResultadoAsync(uid, resultado, cancellationToken);
    }
}
