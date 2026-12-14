using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Donadores;

public interface IProcesoDonador
{
    Task<Guid?> EvaluarAsync(EvaluacionDonador datos, CancellationToken token);
    Task<Guid?> RegistrarExtraccionAsync(ExtraccionDonador datos, CancellationToken token);
}

public sealed record EvaluacionDonador(Guid DonadorUid, string Decision, string? Motivo, DateTimeOffset Fecha);
public sealed record ExtraccionDonador(Guid DonadorUid, Guid EvaluacionUid, string Resultado,
    DateTimeOffset Inicio, DateTimeOffset Fin, string? Incidencia, string? Destino);

public sealed record EvaluarDonador(Guid DonadorUid, string? Decision, string? Motivo) : IRequest<Guid>;
public sealed record RegistrarExtraccion(Guid DonadorUid, Guid EvaluacionUid, string? Resultado,
    DateTimeOffset Inicio, DateTimeOffset Fin, string? Incidencia, string? Destino) : IRequest<Guid>;

public sealed class EvaluarDonadorHandler(IProcesoDonador proceso, TimeProvider reloj)
    : IRequestHandler<EvaluarDonador, Guid>
{
    public async Task<Guid> Handle(EvaluarDonador request, CancellationToken cancellationToken)
    {
        var donador = Entrada.Uid(request.DonadorUid, "donadorUid");
        var decision = Entrada.Texto(request.Decision, "decision", 20).ToUpperInvariant();
        if (decision is not ("ELIGIBLE" or "DEFERRED" or "INELIGIBLE"))
        {
            throw new EntradaInvalida("decision", "Usa ELIGIBLE, DEFERRED o INELIGIBLE.");
        }

        var motivo = decision == "ELIGIBLE" && string.IsNullOrWhiteSpace(request.Motivo)
            ? null : Entrada.Texto(request.Motivo, "motivo", 500);
        var datos = new EvaluacionDonador(donador, decision, motivo, reloj.GetUtcNow());
        return await proceso.EvaluarAsync(datos, cancellationToken)
            ?? throw new RecursoNoEncontrado("No se encontró un donador activo.");
    }
}

public sealed class RegistrarExtraccionHandler(IProcesoDonador proceso, TimeProvider reloj)
    : IRequestHandler<RegistrarExtraccion, Guid>
{
    public async Task<Guid> Handle(RegistrarExtraccion request, CancellationToken cancellationToken)
    {
        var donador = Entrada.Uid(request.DonadorUid, "donadorUid");
        var evaluacion = Entrada.Uid(request.EvaluacionUid, "evaluacionUid");
        var resultado = Entrada.Texto(request.Resultado, "resultado", 20).ToUpperInvariant();
        if (resultado is not ("COMPLETED" or "INCOMPLETE" or "STOPPED"))
        {
            throw new EntradaInvalida("resultado", "Usa COMPLETED, INCOMPLETE o STOPPED.");
        }

        if (request.Inicio == default || request.Fin < request.Inicio || request.Fin > reloj.GetUtcNow())
        {
            throw new EntradaInvalida("fin", "Indica fechas válidas para una extracción que ya terminó.");
        }

        var incidencia = TextoDeExtraccion(request.Incidencia, "incidencia", resultado);
        var destino = TextoDeExtraccion(request.Destino, "destino", resultado);
        var datos = new ExtraccionDonador(donador, evaluacion, resultado, request.Inicio, request.Fin, incidencia, destino);
        return await proceso.RegistrarExtraccionAsync(datos, cancellationToken)
            ?? throw new ConflictoSuministro("La extracción requiere la última evaluación elegible del donador y que aún no tenga extracción.");
    }

    private static string? TextoDeExtraccion(string? valor, string campo, string resultado) =>
        resultado == "COMPLETED" && string.IsNullOrWhiteSpace(valor) ? null : Entrada.Texto(valor, campo, 500);
}
