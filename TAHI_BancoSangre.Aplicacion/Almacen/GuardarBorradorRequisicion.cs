using System.Text.Json;
using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Almacen;

public sealed record PartidaRequisicion(string? Clave, int Cantidad, string? UnidadBase);
public sealed record GuardarBorradorRequisicion(Guid BorradorId, Guid AreaSolicitanteId,
    string? Prioridad, IReadOnlyList<PartidaRequisicion>? Partidas) : IRequest<Guid>;
public sealed record PartidaRequisicionValidada(string Clave, int Cantidad, string UnidadBase);
public sealed record BorradorRequisicionValidado(Guid BorradorId, Guid AreaSolicitanteId, string Prioridad,
    IReadOnlyList<PartidaRequisicionValidada> Partidas, string PeticionJson);

public interface IBorradoresRequisicion
{
    Task<Guid> GuardarAsync(BorradorRequisicionValidado borrador, CancellationToken cancellationToken);
}

public sealed class GuardarBorradorRequisicionHandler(IBorradoresRequisicion borradores)
    : IRequestHandler<GuardarBorradorRequisicion, Guid>
{
    public Task<Guid> Handle(GuardarBorradorRequisicion request, CancellationToken cancellationToken)
    {
        var borrador = Entrada.Uid(request.BorradorId, "borradorId");
        var area = Entrada.Uid(request.AreaSolicitanteId, "areaSolicitanteId");
        var prioridad = request.Prioridad is null ? "NORMAL" : Entrada.Codigo(request.Prioridad, "prioridad", 12);
        if (prioridad is not ("NORMAL" or "URGENTE"))
            throw new EntradaInvalida("prioridad", "Usa NORMAL o URGENTE.");
        if (request.Partidas is null || request.Partidas.Count is < 1 or > 50 || request.Partidas.Any(p => p is null))
            throw new EntradaInvalida("partidas", "Indica entre 1 y 50 partidas válidas.");

        var partidas = request.Partidas.Select(p => new PartidaRequisicionValidada(
            Entrada.Codigo(p.Clave, "clave", 30), Entrada.CantidadPositiva(p.Cantidad),
            Entrada.Codigo(p.UnidadBase, "unidadBase", 20)))
            .OrderBy(p => p.Clave, StringComparer.Ordinal).ToArray();
        if (partidas.Select(p => p.Clave).Distinct(StringComparer.Ordinal).Count() != partidas.Length)
            throw new EntradaInvalida("partidas", "No repitas la misma clave.");

        var peticion = JsonSerializer.Serialize(new
        {
            borradorId = borrador,
            areaSolicitanteId = area,
            moduloOrigen = "BS",
            prioridad,
            partidas = partidas.Select(p => new { clave = p.Clave, cantidad = p.Cantidad })
        });
        return borradores.GuardarAsync(new(borrador, area, prioridad, partidas, peticion), cancellationToken);
    }
}
