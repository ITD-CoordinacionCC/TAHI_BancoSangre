using MediatR;
using TAHI_BancoSangre.Aplicacion.Solicitudes;

namespace TAHI_BancoSangre.Aplicacion.Suministro;

public sealed record Disponibilidad(string Componente, int Disponibles, DateTimeOffset ConsultadoEn);
public sealed record LiberacionUnidad(Guid UnidadUid, string Responsable, DateTimeOffset LiberadaEn);
public sealed record BloqueoUnidad(Guid UnidadUid, string Motivo, string? FolioAfectado);
public sealed record ResultadoCruce(Guid UidMuestra, bool Compatible, string Responsable);
public sealed record EntregaSuministro(string FolioEntrega, string FolioSolicitud, IReadOnlyList<Guid> Unidades);

public interface ISuministro
{
    Task<Disponibilidad> ConsultarDisponibilidadAsync(string componente, string? grupo, string? rh, CancellationToken token);
    Task<LiberacionUnidad> LiberarAsync(Guid unidadUid, string responsable, CancellationToken token);
    Task<BloqueoUnidad> BloquearAsync(Guid unidadUid, string motivo, CancellationToken token);
    Task<ResultadoCruce> RegistrarCruceAsync(string folio, Guid unidadUid, ResultadoCruce resultado, CancellationToken token);
    Task<EstadoSolicitud> ReservarAsync(string folio, Guid unidadUid, CancellationToken token);
    Task<EstadoSolicitud> CerrarReservaAsync(string folio, Guid unidadUid, CancellationToken token);
    Task<Registro<EntregaSuministro>> EntregarAsync(string folio, Guid uidOperacion, IReadOnlyList<Guid> unidades, CancellationToken token);
    Task<EntregaSuministro?> ConsultarEntregaAsync(string modulo, string folioEntrega, CancellationToken token);
}

public sealed record ConsultarDisponibilidad(string? Componente, string? Grupo, string? Rh) : IRequest<Disponibilidad>;
public sealed record LiberarUnidad(Guid UnidadUid, string? Responsable) : IRequest<LiberacionUnidad>;
public sealed record BloquearUnidad(Guid UnidadUid, string? Motivo) : IRequest<BloqueoUnidad>;
public sealed record RegistrarCruce(string Folio, Guid UnidadUid, Guid UidMuestra, bool? Compatible, string? Responsable)
    : IRequest<ResultadoCruce>;
public sealed record ReservarUnidad(string Folio, Guid UnidadUid) : IRequest<EstadoSolicitud>;
public sealed record CerrarReservaUnidad(string Folio, Guid UnidadUid) : IRequest<EstadoSolicitud>;
public sealed record RegistrarEntrega(string Folio, Guid UidOperacionOrigen, Guid[]? Unidades)
    : IRequest<Registro<EntregaSuministro>>;
public sealed record ConsultarEntrega(string Modulo, string FolioEntrega) : IRequest<EntregaSuministro?>;

public sealed class SuministroHandler(ISuministro suministro) :
    IRequestHandler<ConsultarDisponibilidad, Disponibilidad>,
    IRequestHandler<LiberarUnidad, LiberacionUnidad>,
    IRequestHandler<BloquearUnidad, BloqueoUnidad>,
    IRequestHandler<RegistrarCruce, ResultadoCruce>,
    IRequestHandler<ReservarUnidad, EstadoSolicitud>,
    IRequestHandler<CerrarReservaUnidad, EstadoSolicitud>,
    IRequestHandler<RegistrarEntrega, Registro<EntregaSuministro>>,
    IRequestHandler<ConsultarEntrega, EntregaSuministro?>
{
    public Task<Disponibilidad> Handle(ConsultarDisponibilidad request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return suministro.ConsultarDisponibilidadAsync(
            Entrada.Texto(request.Componente, "componente").ToUpperInvariant(),
            Entrada.Grupo(request.Grupo), Entrada.Rh(request.Rh), token);
    }

    public Task<LiberacionUnidad> Handle(LiberarUnidad request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return suministro.LiberarAsync(Entrada.Uid(request.UnidadUid, "unidadUid"),
            Entrada.Texto(request.Responsable, "responsable"), token);
    }

    public Task<BloqueoUnidad> Handle(BloquearUnidad request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return suministro.BloquearAsync(Entrada.Uid(request.UnidadUid, "unidadUid"),
            Entrada.Texto(request.Motivo, "motivo"), token);
    }

    public Task<ResultadoCruce> Handle(RegistrarCruce request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var resultado = new ResultadoCruce(Entrada.Uid(request.UidMuestra, "uidMuestra"),
            request.Compatible ?? throw new EntradaInvalida("compatible", "Indica el resultado del cruce simulado."),
            Entrada.Texto(request.Responsable, "responsable"));
        return suministro.RegistrarCruceAsync(Entrada.Texto(request.Folio, "folio"),
            Entrada.Uid(request.UnidadUid, "unidadUid"), resultado, token);
    }

    public Task<EstadoSolicitud> Handle(ReservarUnidad request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return suministro.ReservarAsync(Entrada.Texto(request.Folio, "folio"),
            Entrada.Uid(request.UnidadUid, "unidadUid"), token);
    }

    public Task<EstadoSolicitud> Handle(CerrarReservaUnidad request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return suministro.CerrarReservaAsync(Entrada.Texto(request.Folio, "folio"),
            Entrada.Uid(request.UnidadUid, "unidadUid"), token);
    }

    public Task<Registro<EntregaSuministro>> Handle(RegistrarEntrega request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.Unidades is not { Length: > 0 and <= 50 } unidades
            || unidades.Contains(Guid.Empty) || unidades.Distinct().Count() != unidades.Length)
        {
            throw new EntradaInvalida("unidades", "Indica entre 1 y 50 UIDs de unidad válidos y distintos.");
        }

        return suministro.EntregarAsync(Entrada.Texto(request.Folio, "folio"),
            Entrada.Uid(request.UidOperacionOrigen, "uidOperacionOrigen"), unidades.Order().ToArray(), token);
    }

    public Task<EntregaSuministro?> Handle(ConsultarEntrega request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return suministro.ConsultarEntregaAsync(request.Modulo,
            Entrada.Texto(request.FolioEntrega, "folioEntrega"), token);
    }
}
