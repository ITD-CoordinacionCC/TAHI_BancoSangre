using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Almacen;
using TAHI_BancoSangre.Aplicacion.Solicitudes;

namespace TAHI_BancoSangre.Tests;

public sealed class SolicitudesYAlmacenTests
{
    private static readonly Guid SolicitudUid = Guid.NewGuid();
    private static readonly Guid Operacion = Guid.NewGuid();
    private static readonly string Folio = $"SOL-{SolicitudUid:N}";

    [Fact]
    public async Task Cu23_ModificaCantidadYConservaElModuloDelFolio()
    {
        var puerto = new SolicitudesFalsas();
        var caso = new ModificarSolicitudHandler(puerto, puerto);
        var orden = new ModificarSolicitud("quirofano", Folio, Operacion, 3, "urgente", "Ajuste del servicio");
        var estado = await caso.Handle(orden, default);
        Assert.Equal(Folio, estado.Folio);
        Assert.Equal(3, estado.Solicitadas);
        Assert.Equal(1, estado.Entregadas);
        Assert.Equal(new(SolicitudUid, "quirofano", Operacion, 3, "URGENTE", "Ajuste del servicio"), puerto.Cambio);
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(orden with { Cantidad = 0 }, default));
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(orden with { Prioridad = "no aplica" }, default));
        await Assert.ThrowsAsync<RecursoNoEncontrado>(() => caso.Handle(orden with { Modulo = "urgencias" }, default));
        puerto.Bloquear = true;
        await Assert.ThrowsAsync<ConflictoSuministro>(() => caso.Handle(orden, default));
    }

    [Fact]
    public async Task Cu23_CancelaSaldoYRechazaOperacionVacia()
    {
        var puerto = new SolicitudesFalsas();
        var caso = new CancelarSolicitudHandler(puerto);
        var orden = new CancelarSolicitud("quirofano", Folio, Operacion, "Requerimiento cancelado");
        var estado = await caso.Handle(orden, default);
        Assert.Equal("cancelada", estado.Estado);
        Assert.Equal(1, estado.Entregadas);
        Assert.Equal(2, estado.Canceladas);
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(orden with { UidCancelacionOrigen = Guid.Empty }, default));
        await Assert.ThrowsAsync<RecursoNoEncontrado>(() => caso.Handle(orden with { Modulo = "urgencias" }, default));
    }

    [Theory]
    [InlineData("aceptar", "ACEPTAR")]
    [InlineData("pedir_correccion", "PEDIR_CORRECCION")]
    [InlineData("rechazar", "RECHAZAR")]
    public async Task Cu24_RegistraDecisionMotivoYPrioridadConTriage(string decision, string normalizada)
    {
        var puerto = new SolicitudesFalsas();
        var caso = new RevisarSolicitudHandler(puerto);
        var triage = Guid.NewGuid();
        var orden = new RevisarSolicitud(Folio, Operacion, decision, "normal", triage, "Resultado de revisión");
        await caso.Handle(orden, default);
        Assert.Equal(new(SolicitudUid, Operacion, normalizada, "NORMAL", triage, "Resultado de revisión"), puerto.Revision);
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(orden with { Motivo = "" }, default));
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(orden with { TriageUid = Guid.Empty }, default));
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(orden with { Decision = "otro" }, default));
        puerto.Bloquear = true;
        await Assert.ThrowsAsync<ConflictoSuministro>(() => caso.Handle(orden, default));
    }

    [Theory]
    [InlineData(EstadoConsultaInsumo.Confirmada, 0)]
    [InlineData(EstadoConsultaInsumo.Confirmada, 8)]
    [InlineData(EstadoConsultaInsumo.NoEncontrada, null)]
    [InlineData(EstadoConsultaInsumo.SinCoincidencias, null)]
    [InlineData(EstadoConsultaInsumo.SinAcceso, null)]
    [InlineData(EstadoConsultaInsumo.Indisponible, null)]
    public async Task Cu39_ConservaElResultadoDeAlmacenYRechazaLaClaveInvalida(EstadoConsultaInsumo estado, int? cantidad)
    {
        var puerto = new ConsultaFalsa(new(estado, cantidad));
        var caso = new ConsultarInsumoHandler(puerto);
        var resultado = await caso.Handle(new(" BOLSA-01 "), default);
        Assert.Equal("BOLSA-01", puerto.Clave);
        Assert.Equal(estado, resultado.Estado);
        Assert.Equal((decimal?)cantidad, resultado.Disponibles);
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(new("BOLSA&otro"), default));
        Assert.Equal("BOLSA-01", puerto.Clave);
    }

    [Fact]
    public async Task Cu42_RechazaBorradorAusenteAntesDeEnviar()
    {
        var puerto = new AlmacenSinBorrador();
        var caso = new ConfirmarRequisicionHandler(puerto, puerto);
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(new(Guid.Empty), default));
        await Assert.ThrowsAsync<RecursoNoEncontrado>(() => caso.Handle(new(Operacion), default));
    }

    private sealed class AlmacenSinBorrador : IConfirmacionesRequisicion, IEnvioRequisicionAlmacen
    {
        public Task<EnvioRequisicionPreparado> PrepararAsync(Guid borradorId, CancellationToken token) =>
            Task.FromException<EnvioRequisicionPreparado>(new RecursoNoEncontrado("Borrador inexistente"));

        public Task<AcuseRequisicion> RegistrarResultadoAsync(Guid borradorId, ResultadoEnvioRequisicion resultado, CancellationToken token) =>
            throw new InvalidOperationException("No se debe persistir un acuse sin borrador.");

        public Task<ResultadoEnvioRequisicion> EnviarAsync(byte[] peticionGuardada, CancellationToken token) =>
            throw new InvalidOperationException("No se debe contactar a Almacén sin borrador.");
    }

    private sealed class ConsultaFalsa(ResultadoConsultaInsumo respuesta) : IConsultaInsumoAlmacen
    {
        public string? Clave { get; private set; }
        public Task<ResultadoConsultaInsumo> ConsultarAsync(string clave, CancellationToken token)
        {
            Clave = clave;
            return Task.FromResult(respuesta);
        }
    }

    private sealed class SolicitudesFalsas : ICambiosSolicitud, ISolicitudes, ICancelacionSolicitud
    {
        public CambioSolicitud? Cambio { get; private set; }
        public RevisionSolicitud? Revision { get; private set; }
        public bool Bloquear { get; set; }

        public Task ModificarAsync(CambioSolicitud datos, CancellationToken token)
        {
            if (datos.Modulo != "quirofano") return Task.FromException(new RecursoNoEncontrado("Folio ajeno"));
            if (Bloquear) return Task.FromException(new ConflictoSuministro("Hay unidades comprometidas"));
            Cambio = datos;
            return Task.CompletedTask;
        }

        public Task RevisarAsync(RevisionSolicitud datos, CancellationToken token)
        {
            if (Bloquear) return Task.FromException(new ConflictoSuministro("Hay un despacho previo"));
            Revision = datos;
            return Task.CompletedTask;
        }

        public Task<EstadoSolicitud?> ConsultarAsync(string modulo, string folio, CancellationToken token) =>
            Task.FromResult<EstadoSolicitud?>(new(folio, "en_atencion", Cambio!.Cantidad, 0, 1, Cambio.Cantidad - 1, 0));

        public Task<EstadoSolicitud> CancelarAsync(string modulo, string folio, Guid uidOrigen, string motivo, CancellationToken token) =>
            modulo == "quirofano"
                ? Task.FromResult(new EstadoSolicitud(folio, "cancelada", 3, 0, 1, 0, 2))
                : Task.FromException<EstadoSolicitud>(new RecursoNoEncontrado("Folio ajeno"));

        public Task<Registro<EstadoSolicitud>> RegistrarAsync(string modulo, DatosSolicitud datos, CancellationToken token) =>
            throw new NotSupportedException();

        public Task<Registro<EstadoSolicitud>> RegistrarAdicionalAsync(string modulo, string folioOriginal, DatosAdicional datos, CancellationToken token) =>
            throw new NotSupportedException();
    }
}
