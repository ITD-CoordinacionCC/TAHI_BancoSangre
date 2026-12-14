using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Tests;

public sealed class ConfirmarRecepcionTests
{
    private static readonly Guid Entrega = Guid.Parse("d6345776-63a5-47c4-8872-583943001151");
    private static readonly Guid Unidad = Guid.Parse("d6345776-63a5-47c4-8872-583943001152");
    private static readonly Guid Operacion = Guid.Parse("d6345776-63a5-47c4-8872-583943001153");

    [Fact]
    public async Task EnviaFolioUnidadYOperacionAlPuerto()
    {
        var puerto = new RecepcionesEspia();
        var handler = new ConfirmarRecepcionHandler(puerto);
        var acuse = await handler.Handle(new ConfirmarRecepcion("urgencias", $"ENT-{Entrega:N}",
            Unidad, Operacion, " received ", null), default);

        Assert.True(acuse.Creada);
        Assert.Equal(new RecepcionEntrega("urgencias", Entrega, Unidad, Operacion, "RECEIVED", null), puerto.Datos);
    }

    [Theory]
    [InlineData("DAMAGED")]
    [InlineData("MISSING")]
    [InlineData("OTHER")]
    public async Task UnaDiferenciaExigeNotas(string resultado)
    {
        var puerto = new RecepcionesEspia();
        var handler = new ConfirmarRecepcionHandler(puerto);

        var error = await Assert.ThrowsAsync<EntradaInvalida>(() => handler.Handle(new ConfirmarRecepcion(
            "urgencias", $"ENT-{Entrega:N}", Unidad, Operacion, resultado, " "), default));
        Assert.Equal("notas", error.Campo);
        Assert.Null(puerto.Datos);
    }

    [Fact]
    public async Task RechazaFolioInvalidoAntesDePersistir()
    {
        var puerto = new RecepcionesEspia();
        var handler = new ConfirmarRecepcionHandler(puerto);

        var error = await Assert.ThrowsAsync<EntradaInvalida>(() => handler.Handle(new ConfirmarRecepcion(
            "urgencias", "ENT-123", Unidad, Operacion, "RECEIVED", null), default));
        Assert.Equal("folioEntrega", error.Campo);
        Assert.Null(puerto.Datos);
    }

    private sealed class RecepcionesEspia : IRecepcionesEntrega
    {
        public RecepcionEntrega? Datos { get; private set; }

        public Task<RecepcionRegistrada> RegistrarAsync(RecepcionEntrega datos, CancellationToken token)
        {
            Datos = datos;
            return Task.FromResult(new RecepcionRegistrada(Operacion, true));
        }
    }
}
