using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Donadores;

public interface ILaboratorio
{
    Task<bool> RegistrarMuestraAsync(MuestraDatos datos, CancellationToken token);
    Task<ResultadoAnalisis> GuardarResultadoAsync(AnalisisDatos datos, CancellationToken token);
}

public enum OrigenMuestra { Donacion, Unidad, Solicitud }
public sealed record MuestraDatos(Guid Uid, OrigenMuestra Origen, Guid OrigenUid, string Tipo, DateTimeOffset Fecha);
public sealed record AnalisisDatos(Guid MuestraUid, string Prueba, string Resultado, string? Valor,
    bool Final, Guid? SustituyeUid, string? Motivo);
public sealed record ResultadoAnalisis(Guid Uid, IReadOnlyList<Guid> Unidades);

public sealed record RegistrarMuestra(Guid Uid, OrigenMuestra Origen, Guid OrigenUid, string? Tipo,
    DateTimeOffset Fecha) : IRequest<Guid>;
public sealed record GuardarResultado(Guid MuestraUid, string? Prueba, string? Resultado, string? Valor,
    bool Final, Guid? SustituyeUid, string? Motivo) : IRequest<ResultadoAnalisis>;

public sealed class RegistrarMuestraHandler(ILaboratorio laboratorio, TimeProvider reloj)
    : IRequestHandler<RegistrarMuestra, Guid>
{
    public async Task<Guid> Handle(RegistrarMuestra request, CancellationToken cancellationToken)
    {
        var uid = Entrada.Uid(request.Uid, "uid");
        var origenUid = Entrada.Uid(request.OrigenUid, "origenUid");
        if (!Enum.IsDefined(request.Origen))
            throw new EntradaInvalida("origen", "Elige donacion, unidad o solicitud.");
        if (request.Fecha == default || request.Fecha > reloj.GetUtcNow())
            throw new EntradaInvalida("fecha", "Indica la fecha válida de recolección.");

        var tipo = Entrada.Codigo(request.Tipo, "tipo", 40);
        if (!await laboratorio.RegistrarMuestraAsync(
            new MuestraDatos(uid, request.Origen, origenUid, tipo, request.Fecha), cancellationToken))
            throw new ConflictoSuministro("El UID de muestra ya está registrado.");
        return uid;
    }
}

public sealed class GuardarResultadoHandler(ILaboratorio laboratorio) : IRequestHandler<GuardarResultado, ResultadoAnalisis>
{
    public Task<ResultadoAnalisis> Handle(GuardarResultado request, CancellationToken cancellationToken)
    {
        var muestra = Entrada.Uid(request.MuestraUid, "muestraUid");
        var prueba = Entrada.Codigo(request.Prueba, "prueba", 40);
        var resultado = Entrada.Codigo(request.Resultado, "resultado", 40);
        var valor = string.IsNullOrWhiteSpace(request.Valor) ? null : Entrada.Texto(request.Valor, "valor", 200);
        var anterior = request.SustituyeUid is { } uid ? Entrada.Uid(uid, "sustituyeUid") : (Guid?)null;
        if (anterior is null && !string.IsNullOrWhiteSpace(request.Motivo))
            throw new EntradaInvalida("motivo", "Para corregir, indica el UID del resultado previo.");
        var motivo = anterior is null ? null : Entrada.Texto(request.Motivo, "motivo", 500);
        return laboratorio.GuardarResultadoAsync(new AnalisisDatos(muestra, prueba, resultado, valor,
            request.Final, anterior, motivo), cancellationToken);
    }
}
