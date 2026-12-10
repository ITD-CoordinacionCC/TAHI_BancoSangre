using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Suministro;

public interface IRecepcionesEntrega
{
    Task<RecepcionRegistrada> RegistrarAsync(RecepcionEntrega datos, CancellationToken token);
}

public interface IRecepcionPorEntrega
{
    Task<RecepcionRegistrada> RegistrarAsync(RecepcionPorEntrega datos, CancellationToken token);
}

public sealed record RecepcionEntrega(string Modulo, Guid EntregaUid, Guid UnidadUid, Guid OperacionUid,
    string Resultado, string? Notas);
public sealed record RecepcionRegistrada(Guid RecepcionUid, bool Creada);
public sealed record ConfirmarRecepcion(string Modulo, string FolioEntrega, Guid UnidadUid, Guid OperacionUid,
    string? Resultado, string? Notas) : IRequest<RecepcionRegistrada>;
public sealed record RecepcionPorEntrega(string Modulo, Guid EntregaUid, Guid OperacionUid, Guid[] Unidades,
    string? Observacion);
public sealed record ConfirmarRecepcionPorEntrega(string Modulo, string FolioEntrega, Guid OperacionUid,
    Guid[]? Unidades, string? Observacion) : IRequest<RecepcionRegistrada>;

public sealed class ConfirmarRecepcionHandler(IRecepcionesEntrega recepciones)
    : IRequestHandler<ConfirmarRecepcion, RecepcionRegistrada>
{
    public Task<RecepcionRegistrada> Handle(ConfirmarRecepcion request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entrega = FolioEntrega.Leer(request.FolioEntrega);

        var resultado = Entrada.Codigo(request.Resultado, "resultado", 24);
        if (resultado is not ("RECEIVED" or "DAMAGED" or "MISSING" or "OTHER"))
            throw new EntradaInvalida("resultado", "Usa RECEIVED, DAMAGED, MISSING u OTHER.");
        var notas = resultado == "RECEIVED" && string.IsNullOrWhiteSpace(request.Notas)
            ? null : Entrada.Texto(request.Notas, "notas", 500);
        var datos = new RecepcionEntrega(request.Modulo, entrega, Entrada.Uid(request.UnidadUid, "unidadUid"),
            Entrada.Uid(request.OperacionUid, "idOperacionOrigen"), resultado, notas);
        return recepciones.RegistrarAsync(datos, cancellationToken);
    }
}

public sealed class ConfirmarRecepcionPorEntregaHandler(IRecepcionPorEntrega recepciones)
    : IRequestHandler<ConfirmarRecepcionPorEntrega, RecepcionRegistrada>
{
    public Task<RecepcionRegistrada> Handle(ConfirmarRecepcionPorEntrega request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entrega = FolioEntrega.Leer(request.FolioEntrega);
        if (request.Unidades is not { Length: <= 50 } unidades || unidades.Contains(Guid.Empty)
            || unidades.Distinct().Count() != unidades.Length)
            throw new EntradaInvalida("unidadesRecibidas", "Envía una lista de hasta 50 UIDs válidos sin duplicados.");
        var observacion = string.IsNullOrWhiteSpace(request.Observacion)
            ? null : Entrada.Texto(request.Observacion, "observacion", 500);
        return recepciones.RegistrarAsync(new RecepcionPorEntrega(request.Modulo, entrega,
            Entrada.Uid(request.OperacionUid, "idOperacionOrigen"), unidades.Order().ToArray(), observacion), cancellationToken);
    }
}

internal static class FolioEntrega
{
    internal static Guid Leer(string valor)
    {
        var folio = Entrada.Texto(valor, "folioEntrega");
        if (!folio.StartsWith("ENT-", StringComparison.OrdinalIgnoreCase)
            || !Guid.TryParseExact(folio[4..], "N", out var entrega) || entrega == Guid.Empty)
            throw new EntradaInvalida("folioEntrega", "Indica un folio de entrega válido.");
        return entrega;
    }
}
