using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Donadores;
using TAHI_BancoSangre.Aplicacion.Inventario;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Tests;

public sealed class Fase4ValidacionesTests
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Uid = Guid.Parse("0aef67e1-d4fe-496c-afb9-285354036891");

    [Fact]
    public async Task Cu06_DescartaMuestraRecolectadaEnElFuturo()
    {
        var handler = new RegistrarMuestraHandler(new LaboratorioEspia(), new RelojFijo());
        var error = await Assert.ThrowsAsync<EntradaInvalida>(() => handler.Handle(
            new RegistrarMuestra(Uid, OrigenMuestra.Donacion, Uid, "MUESTRA", Ahora.AddMinutes(1)), default));
        Assert.Equal("fecha", error.Campo);
    }

    [Fact]
    public async Task Cu07_NormalizaCodigosYConservaMotivoDeCorreccion()
    {
        var laboratorio = new LaboratorioEspia();
        var handler = new GuardarResultadoHandler(laboratorio);
        await handler.Handle(new GuardarResultado(Uid, " prueba_a ", " final_1 ", null, true, Uid, " corrección "), default);
        Assert.Equal(new AnalisisDatos(Uid, "PRUEBA_A", "FINAL_1", null, true, Uid, "corrección"), laboratorio.Ultimo);
    }

    [Fact]
    public async Task Cu07_RechazaCorreccionSinMotivo()
    {
        var laboratorio = new LaboratorioEspia();
        var handler = new GuardarResultadoHandler(laboratorio);
        var error = await Assert.ThrowsAsync<EntradaInvalida>(() => handler.Handle(
            new GuardarResultado(Uid, "PRUEBA", "RESULTADO", null, true, Uid, null), default));
        Assert.Equal("motivo", error.Campo);
        Assert.Null(laboratorio.Ultimo);
    }

    [Fact]
    public async Task Cu08_DescartaCaducidadEnElLimite()
    {
        var handler = new ProcesarComponenteHandler(new ProcesamientoEstricto(), new RelojFijo());
        var error = await Assert.ThrowsAsync<EntradaInvalida>(() => handler.Handle(
            new ProcesarComponente(Uid, "UNIDAD-1", "PLASMA", "VARIANTE", "V1", Uid, Ahora), default));
        Assert.Equal("caducidad", error.Campo);
    }

    [Fact]
    public async Task Cu09_BloqueoSinMotivoSeRechaza()
    {
        var handler = new BloquearComponenteHandler(new ProcesamientoEstricto());
        var error = await Assert.ThrowsAsync<EntradaInvalida>(() =>
            handler.Handle(new BloquearComponente(Uid, "CONTROL", " "), default));
        Assert.Equal("motivo", error.Campo);
    }

    [Fact]
    public async Task Cu10_LiberacionExigeUidDeRevision()
    {
        var handler = new LiberarComponenteHandler(new ProcesamientoEstricto());
        var error = await Assert.ThrowsAsync<EntradaInvalida>(() =>
            handler.Handle(new LiberarComponente(Uid, Guid.Empty), default));
        Assert.Equal("revisionUid", error.Campo);
    }

    [Fact]
    public async Task Cu32_RechazaUnModuloNoHabilitado()
    {
        var handler = new ReportarEventoAdversoHandler(new HemovigilanciaEstricta());
        var error = await Assert.ThrowsAsync<EntradaInvalida>(() => handler.Handle(
            new ReportarEventoAdverso("almacen", Uid, null, null, "EVENTO", "Descripción", []), default));
        Assert.Equal("modulo", error.Campo);
    }

    [Fact]
    public async Task Cu33_SeguimientoRechazaUnidadesDuplicadas()
    {
        var handler = new RegistrarSeguimientoAdversoHandler(new HemovigilanciaEstricta());
        var error = await Assert.ThrowsAsync<EntradaInvalida>(() => handler.Handle(
            new RegistrarSeguimientoAdverso(Uid, "Hallazgos", "Acciones", true, [Uid, Uid]), default));
        Assert.Equal("unidades", error.Campo);
    }

    [Fact]
    public async Task Cu34_CierreExigeUnaResolucion()
    {
        var handler = new CerrarEventoAdversoHandler(new HemovigilanciaEstricta());
        var error = await Assert.ThrowsAsync<EntradaInvalida>(() =>
            handler.Handle(new CerrarEventoAdverso(Uid, null), default));
        Assert.Equal("resolucion", error.Campo);
    }

    private sealed class RelojFijo : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Ahora;
    }

    private sealed class LaboratorioEspia : ILaboratorio
    {
        public AnalisisDatos? Ultimo { get; private set; }
        public Task<bool> RegistrarMuestraAsync(MuestraDatos datos, CancellationToken token) =>
            throw new InvalidOperationException("La validación debía detener la operación.");
        public Task<ResultadoAnalisis> GuardarResultadoAsync(AnalisisDatos datos, CancellationToken token)
        {
            Ultimo = datos;
            return Task.FromResult(new ResultadoAnalisis(Uid, []));
        }
    }

    private sealed class ProcesamientoEstricto : IProcesamiento
    {
        public Task<Guid> ProcesarAsync(ComponenteProcesado datos, CancellationToken token) =>
            throw new InvalidOperationException("La validación debía detener la operación.");
        public Task<IReadOnlyList<Guid>> BloquearAsync(Guid unidad, string codigo, string motivo, CancellationToken token) =>
            throw new InvalidOperationException("La validación debía detener la operación.");
        public Task LiberarAsync(Guid unidad, Guid revision, CancellationToken token) =>
            throw new InvalidOperationException("La validación debía detener la operación.");
    }

    private sealed class HemovigilanciaEstricta : IHemovigilancia
    {
        public Task<Registro<Guid>> ReportarAsync(ReporteAdverso datos, CancellationToken token) =>
            throw new InvalidOperationException("La validación debía detener la operación.");
        public Task<Guid> SeguirAsync(SeguimientoAdverso datos, CancellationToken token) =>
            throw new InvalidOperationException("La validación debía detener la operación.");
        public Task CerrarAsync(Guid reporte, string resolucion, CancellationToken token) =>
            throw new InvalidOperationException("La validación debía detener la operación.");
    }
}
