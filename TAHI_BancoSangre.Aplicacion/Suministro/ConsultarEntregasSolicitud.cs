using MediatR;
using TAHI_BancoSangre.Aplicacion.Solicitudes;

namespace TAHI_BancoSangre.Aplicacion.Suministro;

public sealed record ConsultarEntregasSolicitud(string Modulo, string Folio) : IRequest<IReadOnlyList<EntregaSuministro>?>;

public sealed class ConsultarEntregasSolicitudHandler(ISolicitudes solicitudes)
    : IRequestHandler<ConsultarEntregasSolicitud, IReadOnlyList<EntregaSuministro>?>
{
    public async Task<IReadOnlyList<EntregaSuministro>?> Handle(ConsultarEntregasSolicitud request, CancellationToken token)
    {
        var folio = Entrada.Texto(request.Folio, "folio");
        if (!folio.StartsWith("SOL-", StringComparison.OrdinalIgnoreCase) || !Guid.TryParseExact(folio[4..], "N", out var solicitud) || solicitud == Guid.Empty)
            throw new EntradaInvalida("folio", "Indica un folio de solicitud válido.");
        return (await solicitudes.ConsultarAsync(request.Modulo, $"SOL-{solicitud:N}", token))?.Entregas;
    }
}
