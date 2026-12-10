using System.Text.Json;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Almacen;

namespace TAHI_BancoSangre.Tests;

public sealed class GuardarBorradorRequisicionTests
{
    [Fact]
    public async Task GuardaPeticionConIdentificadorYPartidasEnFormatoDeAlmacen()
    {
        var persistencia = new AlmacenFicticio();
        var id = Guid.NewGuid();
        var area = Guid.NewGuid();
        var manejador = new GuardarBorradorRequisicionHandler(persistencia);
        var resultado = await manejador.Handle(new(id, area, null,
            [new("JERINGA", 4, "pza"), new("BOL-RECOL-450", 20, "PZA")]), default);

        Assert.Equal(id, resultado);
        var guardado = Assert.IsType<BorradorRequisicionValidado>(persistencia.Guardado);
        Assert.Equal("NORMAL", guardado.Prioridad);
        Assert.Equal("PZA", guardado.Partidas[0].UnidadBase);
        using var documento = JsonDocument.Parse(guardado.PeticionJson);
        var raiz = documento.RootElement;
        Assert.Equal(id, raiz.GetProperty("borradorId").GetGuid());
        Assert.Equal(area, raiz.GetProperty("areaSolicitanteId").GetGuid());
        Assert.Equal("BS", raiz.GetProperty("moduloOrigen").GetString());
        Assert.Equal("BOL-RECOL-450", raiz.GetProperty("partidas")[0].GetProperty("clave").GetString());
        Assert.False(raiz.GetProperty("partidas")[0].TryGetProperty("unidadBase", out _));
    }

    [Fact]
    public async Task RechazaClavesRepetidasSinGuardar()
    {
        var persistencia = new AlmacenFicticio();
        var manejador = new GuardarBorradorRequisicionHandler(persistencia);
        await Assert.ThrowsAsync<EntradaInvalida>(() => manejador.Handle(new(Guid.NewGuid(), Guid.NewGuid(), "NORMAL",
            [new("bolsa", 1, "PZA"), new("BOLSA", 2, "PZA")]), default));
        Assert.Null(persistencia.Guardado);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task RechazaCantidadesNoPositivas(int cantidad)
    {
        var persistencia = new AlmacenFicticio();
        var manejador = new GuardarBorradorRequisicionHandler(persistencia);
        await Assert.ThrowsAsync<EntradaInvalida>(() => manejador.Handle(new(Guid.NewGuid(), Guid.NewGuid(), "NORMAL",
            [new("BOLSA", cantidad, "PZA")]), default));
        Assert.Null(persistencia.Guardado);
    }

    [Fact]
    public async Task RechazaClaveMasLargaQueElContratoPublicado()
    {
        var persistencia = new AlmacenFicticio();
        var manejador = new GuardarBorradorRequisicionHandler(persistencia);
        await Assert.ThrowsAsync<EntradaInvalida>(() => manejador.Handle(new(Guid.NewGuid(), Guid.NewGuid(), "NORMAL",
            [new(new string('A', 31), 1, "PZA")]), default));
        Assert.Null(persistencia.Guardado);
    }

    private sealed class AlmacenFicticio : IBorradoresRequisicion
    {
        public BorradorRequisicionValidado? Guardado { get; private set; }
        public Task<Guid> GuardarAsync(BorradorRequisicionValidado borrador, CancellationToken cancellationToken)
        {
            Guardado = borrador;
            return Task.FromResult(borrador.BorradorId);
        }
    }
}
