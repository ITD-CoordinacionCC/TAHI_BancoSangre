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
    Disponibilidad ConsultarDisponibilidad(string componente, string? grupo, string? rh);
    LiberacionUnidad Liberar(Guid unidadUid, string responsable);
    BloqueoUnidad Bloquear(Guid unidadUid, string motivo);
    ResultadoCruce RegistrarCruce(string folio, Guid unidadUid, ResultadoCruce resultado);
    EstadoSolicitud Reservar(string folio, Guid unidadUid);
    EstadoSolicitud CerrarReserva(string folio, Guid unidadUid);
    Registro<EntregaSuministro> Entregar(string folio, Guid uidOperacion, IReadOnlyList<Guid> unidades);
    EntregaSuministro? ConsultarEntrega(string modulo, string folioEntrega);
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
        return Task.FromResult(suministro.ConsultarDisponibilidad(
            Entrada.Texto(request.Componente, "componente").ToUpperInvariant(),
            Entrada.Grupo(request.Grupo), Entrada.Rh(request.Rh)));
    }

    public Task<LiberacionUnidad> Handle(LiberarUnidad request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(suministro.Liberar(Entrada.Uid(request.UnidadUid, "unidadUid"),
            Entrada.Texto(request.Responsable, "responsable")));
    }

    public Task<BloqueoUnidad> Handle(BloquearUnidad request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(suministro.Bloquear(Entrada.Uid(request.UnidadUid, "unidadUid"),
            Entrada.Texto(request.Motivo, "motivo")));
    }

    public Task<ResultadoCruce> Handle(RegistrarCruce request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var resultado = new ResultadoCruce(Entrada.Uid(request.UidMuestra, "uidMuestra"),
            request.Compatible ?? throw new EntradaInvalida("compatible", "Indica el resultado del cruce simulado."),
            Entrada.Texto(request.Responsable, "responsable"));
        return Task.FromResult(suministro.RegistrarCruce(Entrada.Texto(request.Folio, "folio"),
            Entrada.Uid(request.UnidadUid, "unidadUid"), resultado));
    }

    public Task<EstadoSolicitud> Handle(ReservarUnidad request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(suministro.Reservar(Entrada.Texto(request.Folio, "folio"),
            Entrada.Uid(request.UnidadUid, "unidadUid")));
    }

    public Task<EstadoSolicitud> Handle(CerrarReservaUnidad request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(suministro.CerrarReserva(Entrada.Texto(request.Folio, "folio"),
            Entrada.Uid(request.UnidadUid, "unidadUid")));
    }

    public Task<Registro<EntregaSuministro>> Handle(RegistrarEntrega request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.Unidades is not { Length: > 0 } unidades
            || unidades.Contains(Guid.Empty) || unidades.Distinct().Count() != unidades.Length)
        {
            throw new EntradaInvalida("unidades", "Indica al menos un UID de unidad válido sin duplicados.");
        }

        return Task.FromResult(suministro.Entregar(Entrada.Texto(request.Folio, "folio"),
            Entrada.Uid(request.UidOperacionOrigen, "uidOperacionOrigen"), unidades.Order().ToArray()));
    }

    public Task<EntregaSuministro?> Handle(ConsultarEntrega request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(suministro.ConsultarEntrega(request.Modulo,
            Entrada.Texto(request.FolioEntrega, "folioEntrega")));
    }
}
