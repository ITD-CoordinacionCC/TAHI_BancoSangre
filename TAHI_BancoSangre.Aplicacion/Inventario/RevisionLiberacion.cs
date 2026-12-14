using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Inventario;

public sealed record RegistrarRevisionLiberacion(Guid UnidadUid, Guid RevisionUid, Guid ResultadoAboUid,
    Guid ResultadoRhUid, DateTimeOffset ValidaHasta, string? Referencia) : IRequest<Guid>;

public interface IRegistroRevisionLiberacion
{
    Task<Guid> RegistrarAsync(RegistrarRevisionLiberacion revision, CancellationToken token);
}

public sealed class RegistrarRevisionLiberacionHandler(IRegistroRevisionLiberacion revisiones)
    : IRequestHandler<RegistrarRevisionLiberacion, Guid>
{
    public Task<Guid> Handle(RegistrarRevisionLiberacion request, CancellationToken cancellationToken)
    {
        Entrada.Uid(request.UnidadUid, "unidadUid");
        Entrada.Uid(request.RevisionUid, "revisionUid");
        Entrada.Uid(request.ResultadoAboUid, "resultadoAboUid");
        Entrada.Uid(request.ResultadoRhUid, "resultadoRhUid");
        if (request.ResultadoAboUid == request.ResultadoRhUid)
            throw new EntradaInvalida("resultadoRhUid", "Indica resultados distintos para grupo y Rh.");
        if (request.ValidaHasta == default)
            throw new EntradaInvalida("validaHasta", "Indica la fecha y hora de vigencia.");
        return revisiones.RegistrarAsync(request with { Referencia = Entrada.Texto(request.Referencia, "referencia", 200) }, cancellationToken);
    }
}
