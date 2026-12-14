using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Suministro;

public interface IDestinosEntrega
{
    Task<Registro<Guid>> RegistrarTransfusionAsync(string modulo, Guid entrega, Guid unidad, Guid origen,
        DateTimeOffset informadoEn, CancellationToken token);
}

public sealed record ReportarTransfusion(string Modulo, string FolioEntrega, Guid Unidad, Guid IdOperacionOrigen,
    string? Destino, DateTimeOffset? InformadoEn) : IRequest<Registro<Guid>>;

public sealed class ReportarTransfusionHandler(IDestinosEntrega destinos) : IRequestHandler<ReportarTransfusion, Registro<Guid>>
{
    public Task<Registro<Guid>> Handle(ReportarTransfusion request, CancellationToken cancellationToken)
    {
        var folio = Entrada.Texto(request.FolioEntrega, "folioEntrega");
        if (!folio.StartsWith("ENT-", StringComparison.OrdinalIgnoreCase) || !Guid.TryParseExact(folio[4..], "N", out var entrega) || entrega == Guid.Empty)
            throw new EntradaInvalida("folioEntrega", "Indica un folio de entrega válido.");
        if (Entrada.Texto(request.Destino, "destino") != "TRANSFUNDIDA")
            throw new EntradaInvalida("destino", "En esta demostración se admite TRANSFUNDIDA.");
        if (request.InformadoEn is not { } fecha || fecha == default || fecha.Offset != TimeSpan.Zero)
            throw new EntradaInvalida("informadoEn", "Indica fecha y hora en UTC.");
        return destinos.RegistrarTransfusionAsync(request.Modulo, entrega, Entrada.Uid(request.Unidad, "unidadUid"),
            Entrada.Uid(request.IdOperacionOrigen, "idOperacionOrigen"), fecha, cancellationToken);
    }
}
