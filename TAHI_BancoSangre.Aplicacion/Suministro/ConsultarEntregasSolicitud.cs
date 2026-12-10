using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Suministro;

public interface IEntregasSolicitud
{
    Task<IReadOnlyList<EntregaSuministro>?> ConsultarAsync(string modulo, Guid solicitud, CancellationToken token);
}

public sealed record ConsultarEntregasSolicitud(string Modulo, string Folio) : IRequest<IReadOnlyList<EntregaSuministro>?>;

public sealed class ConsultarEntregasSolicitudHandler(IEntregasSolicitud entregas)
    : IRequestHandler<ConsultarEntregasSolicitud, IReadOnlyList<EntregaSuministro>?>
{
    public Task<IReadOnlyList<EntregaSuministro>?> Handle(ConsultarEntregasSolicitud request, CancellationToken token)
    {
        var folio = Entrada.Texto(request.Folio, "folio");
        if (!folio.StartsWith("SOL-", StringComparison.OrdinalIgnoreCase) || !Guid.TryParseExact(folio[4..], "N", out var solicitud) || solicitud == Guid.Empty)
            throw new EntradaInvalida("folio", "Indica un folio de solicitud válido.");
        return entregas.ConsultarAsync(request.Modulo, solicitud, token);
    }
}
