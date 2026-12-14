using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Inventario;

namespace TAHI_BancoSangre.Tests;

public sealed class ControlOperativoTests
{
    private static readonly Guid Operacion = Guid.NewGuid();
    private static readonly Guid Unidad = Guid.NewGuid();
    private static readonly Guid Origen = Guid.NewGuid();
    private static readonly Guid Destino = Guid.NewGuid();
    private static readonly Guid Equipo = Guid.NewGuid();
    private static readonly DateTimeOffset Ahora = new(2026, 12, 10, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Cu12_TrasladoValidoYRechazoDeDestinoIgual()
    {
        var puerto = new InventarioFalso();
        var caso = new TrasladarUnidadHandler(puerto);
        var orden = new TrasladarUnidad(Unidad, Origen, Destino, Operacion, "  Cambio de cámara ");
        await caso.Handle(orden, default);
        Assert.Equal(orden with { Motivo = "Cambio de cámara" }, puerto.Traslado);
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(orden with { UbicacionDestinoUid = Origen }, default));
        Assert.Equal(Destino, puerto.Traslado!.UbicacionDestinoUid);
        puerto.Error = new ConflictoSuministro("Unidad reservada");
        await Assert.ThrowsAsync<ConflictoSuministro>(() => caso.Handle(orden, default));
    }

    [Fact]
    public async Task Cu13_ValidaLecturaYRechazaFechaFutura()
    {
        var puerto = new RefrigeracionFalsa();
        var caso = new RegistrarLecturaTemperaturaHandler(puerto, new Reloj());
        var lectura = new RegistrarLecturaTemperatura(Equipo, Operacion, Ahora.AddMinutes(-1), 4.50m, "manual");
        await caso.Handle(lectura, default);
        Assert.Equal(lectura with { Origen = "MANUAL" }, puerto.Lectura);
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(lectura with { MedidaUtc = Ahora.AddSeconds(1) }, default));
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(lectura with { Celsius = 4.501m }, default));
    }

    [Theory]
    [InlineData(null, null, "SIN_LECTURA")]
    [InlineData(16, true, "DESACTUALIZADA")]
    [InlineData(2, true, "EN_RANGO")]
    [InlineData(2, false, "FUERA_DE_RANGO")]
    [InlineData(2, null, "SIN_RANGO_CONFIGURADO")]
    public async Task Cu13_DistingueAusenciaVigenciaYRango(int? minutos, bool? rango, string estado)
    {
        var lectura = minutos is int edad ? new LecturaTemperatura(Ahora.AddMinutes(-edad), 5, "SENSOR") : null;
        var puerto = new RefrigeracionFalsa { Temperatura = new(lectura, rango, 15) };
        var caso = new ConsultarTemperaturaHandler(puerto, new Reloj());
        var resultado = await caso.Handle(new(Equipo), default);
        Assert.Equal(estado, resultado.Estado);
        Assert.Equal(lectura, resultado.Lectura);
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(new(Guid.Empty), default));
    }

    [Fact]
    public async Task Cu14_EnviaLaDisposicionYRechazaFaltaDeEvidencia()
    {
        var puerto = new RefrigeracionFalsa();
        var caso = new ResolverIncidenciaConservacionHandler(puerto);
        var orden = new ResolverIncidenciaConservacion(Equipo, Unidad, Operacion, "levantar_bloqueo", "Revisión documentada");
        await caso.Handle(orden, default);
        Assert.Equal("LEVANTAR_BLOQUEO", puerto.Disposicion!.Disposicion);
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(orden with { Evidencia = " " }, default));
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(orden with { Disposicion = "LIBERAR_TODO" }, default));
        puerto.Error = new RecursoNoEncontrado("Unidad ajena a la incidencia");
        await Assert.ThrowsAsync<RecursoNoEncontrado>(() => caso.Handle(orden, default));
    }

    [Fact]
    public async Task Cu16_UsaElRelojYRechazaHorizontesFueraDeRango()
    {
        var puerto = new InventarioFalso();
        var caso = new ConsultarAlertasCaducidadHandler(puerto, new Reloj());
        var resultado = await caso.Handle(new(24), default);
        Assert.Equal((Ahora, Ahora.AddHours(24)), puerto.Horizonte);
        Assert.Collection(resultado, alerta => Assert.Equal("VENCIDA", alerta.Estado),
            alerta => Assert.Equal("PROXIMA_A_VENCER", alerta.Estado));
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(new(0), default));
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(new(721), default));
    }

    [Fact]
    public async Task Cu17_BajaConDestinoYRechazoDeUnidadComprometida()
    {
        var puerto = new InventarioFalso();
        var caso = new DarBajaUnidadHandler(puerto);
        var orden = new DarBajaUnidad(Unidad, Operacion, "Caducidad registrada", "  Disposición documentada  ");
        await caso.Handle(orden, default);
        Assert.Equal("Disposición documentada", puerto.Baja!.Destino);
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(orden with { Destino = null }, default));
        puerto.Error = new ConflictoSuministro("Unidad reservada");
        await Assert.ThrowsAsync<ConflictoSuministro>(() => caso.Handle(orden, default));
    }

    [Fact]
    public async Task Cu18_ConciliacionAdmiteConteoCeroYRechazaDuplicados()
    {
        var puerto = new InventarioFalso();
        var caso = new ConciliarInventarioHandler(puerto);
        var orden = new ConciliarInventario(Origen, Operacion, [], "Inventario físico");
        var resultado = await caso.Handle(orden, default);
        Assert.Equal([Unidad], resultado.Faltantes);
        Assert.Empty(resultado.Sobrantes);
        Assert.Empty(puerto.Conciliacion!.UnidadesObservadas!);
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(orden with { UnidadesObservadas = [Unidad, Unidad] }, default));
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(orden with { UnidadesObservadas = null }, default));
        puerto.Error = new RecursoNoEncontrado("Ubicación desconocida");
        await Assert.ThrowsAsync<RecursoNoEncontrado>(() => caso.Handle(orden, default));
    }

    [Fact]
    public async Task Cu19_TrazabilidadConservaDonacionYDestinoYRechazaUnidadInexistente()
    {
        var puerto = new InventarioFalso();
        var caso = new ConsultarTrazabilidadUnidadHandler(puerto);
        var resultado = await caso.Handle(new(Unidad), default);
        Assert.Equal(Unidad, resultado.UnidadUid);
        Assert.Equal(Origen, resultado.DonacionUid);
        Assert.Equal("TRANSFUSED", Assert.Single(resultado.Destinos).Destino);
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(new(Guid.Empty), default));
        puerto.Error = new RecursoNoEncontrado("Unidad no localizada");
        await Assert.ThrowsAsync<RecursoNoEncontrado>(() => caso.Handle(new(Unidad), default));
    }

    [Fact]
    public async Task Cu35_ConsultaEstadoYMantenimientoYRechazaEquipoInexistente()
    {
        var puerto = new RefrigeracionFalsa();
        var caso = new ConsultarEquipoRefrigeracionHandler(puerto);
        var resultado = await caso.Handle(new(Equipo), default);
        Assert.Equal("MAINTENANCE", resultado.Estado);
        Assert.Equal("CALIBRATION", Assert.Single(resultado.Mantenimientos).Tipo);
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(new(Guid.Empty), default));
        puerto.Error = new RecursoNoEncontrado("Equipo no localizado");
        await Assert.ThrowsAsync<RecursoNoEncontrado>(() => caso.Handle(new(Equipo), default));
    }

    [Fact]
    public async Task Cu36_ConfirmaRespaldoYRechazaResultadosContradictorios()
    {
        var puerto = new RefrigeracionFalsa();
        var caso = new ConfirmarRespaldoRefrigeracionHandler(puerto);
        var orden = new ConfirmarRespaldoRefrigeracion(Equipo, Operacion, "active", true, "Confirmación en el equipo");
        await caso.Handle(orden, default);
        Assert.Equal("ACTIVE", puerto.Respaldo!.Resultado);
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(orden with { Resultado = "FAILED" }, default));
        await Assert.ThrowsAsync<EntradaInvalida>(() => caso.Handle(orden with { EquipoRecuperado = null }, default));
        puerto.Error = new RecursoNoEncontrado("Contingencia no localizada");
        await Assert.ThrowsAsync<RecursoNoEncontrado>(() => caso.Handle(orden, default));
    }

    private sealed class Reloj : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Ahora;
    }

    private sealed class InventarioFalso : IControlInventario
    {
        public TrasladarUnidad? Traslado { get; private set; }
        public DarBajaUnidad? Baja { get; private set; }
        public ConciliarInventario? Conciliacion { get; private set; }
        public (DateTimeOffset, DateTimeOffset) Horizonte { get; private set; }
        public Exception? Error { get; set; }

        public Task TrasladarAsync(TrasladarUnidad datos, CancellationToken token)
        {
            if (Error is not null) return Task.FromException(Error);
            Traslado = datos;
            return Task.CompletedTask;
        }

        public Task DarBajaAsync(DarBajaUnidad datos, CancellationToken token)
        {
            if (Error is not null) return Task.FromException(Error);
            Baja = datos;
            return Task.CompletedTask;
        }

        public Task<ConciliacionInventario> ConciliarAsync(ConciliarInventario datos, CancellationToken token)
        {
            if (Error is not null) return Task.FromException<ConciliacionInventario>(Error);
            Conciliacion = datos;
            return Task.FromResult(new ConciliacionInventario(datos.OperacionUid, datos.UbicacionUid, [Unidad], []));
        }

        public Task<IReadOnlyList<AlertaCaducidad>> AlertasAsync(DateTimeOffset ahora, DateTimeOffset hasta, CancellationToken token)
        {
            Horizonte = (ahora, hasta);
            return Task.FromResult<IReadOnlyList<AlertaCaducidad>>([
                new(Unidad, "ERITROCITOS", "VENCIDA", ahora),
                new(Destino, "ERITROCITOS", "PROXIMA_A_VENCER", ahora.AddHours(1))
            ]);
        }

        public Task<TrazabilidadUnidad> TrazarAsync(Guid unidadUid, CancellationToken token) =>
            Error is not null ? Task.FromException<TrazabilidadUnidad>(Error)
                : Task.FromResult(new TrazabilidadUnidad(unidadUid, Origen, "DELIVERED", [],
                    [new(Operacion, "ENT-01", "TRANSFUSED", Ahora)]));
    }

    private sealed class RefrigeracionFalsa : IControlRefrigeracion
    {
        public DatosTemperatura Temperatura { get; init; } = new(null, null, 15);
        public RegistrarLecturaTemperatura? Lectura { get; private set; }
        public ResolverIncidenciaConservacion? Disposicion { get; private set; }
        public ConfirmarRespaldoRefrigeracion? Respaldo { get; private set; }
        public Exception? Error { get; set; }

        public Task RegistrarLecturaAsync(RegistrarLecturaTemperatura datos, CancellationToken token)
        {
            Lectura = datos;
            return Task.CompletedTask;
        }

        public Task<DatosTemperatura> TemperaturaAsync(Guid equipoUid, CancellationToken token) => Task.FromResult(Temperatura);

        public Task<EquipoRefrigeracion> EquipoAsync(Guid equipoUid, CancellationToken token) =>
            Error is not null ? Task.FromException<EquipoRefrigeracion>(Error)
                : Task.FromResult(new EquipoRefrigeracion(equipoUid, "Cámara 1", "MAINTENANCE", "AVAILABLE",
                    [new("CALIBRATION", "SCHEDULED", Ahora.AddDays(1), null, null)]));

        public Task ResolverIncidenciaAsync(ResolverIncidenciaConservacion datos, CancellationToken token)
        {
            if (Error is not null) return Task.FromException(Error);
            Disposicion = datos;
            return Task.CompletedTask;
        }

        public Task ConfirmarRespaldoAsync(ConfirmarRespaldoRefrigeracion datos, CancellationToken token)
        {
            if (Error is not null) return Task.FromException(Error);
            Respaldo = datos;
            return Task.CompletedTask;
        }
    }
}
