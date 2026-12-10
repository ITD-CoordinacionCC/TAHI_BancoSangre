using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Donadores;
using TAHI_BancoSangre.Aplicacion.Inventario;
using TAHI_BancoSangre.Aplicacion.Solicitudes;
using TAHI_BancoSangre.Infraestructura.Demostracion;

namespace TAHI_BancoSangre.Tests;

public sealed class CasosPrioritariosTests
{
    [Fact]
    public async Task Cu02_RegistroRepetido_ConservaUid()
    {
        var handler = new RegistrarDonadorHandler(new DonadoresEnMemoria());
        var nuevo = await handler.Handle(new RegistrarDonador("equipo-01", "Prueba Uno"), CancellationToken.None);
        var repetido = await handler.Handle(new RegistrarDonador(" EQUIPO-01 ", "Prueba Uno"), CancellationToken.None);
        var conflicto = await handler.Handle(new RegistrarDonador("equipo-01", "Otro nombre"), CancellationToken.None);

        Assert.Equal(EstadoRegistro.Creado, nuevo.Estado);
        Assert.NotEqual(Guid.Empty, nuevo.Dato.Uid);
        Assert.Equal(EstadoRegistro.Existente, repetido.Estado);
        Assert.Equal(nuevo.Dato.Uid, repetido.Dato.Uid);
        Assert.Equal(EstadoRegistro.Conflicto, conflicto.Estado);
        Assert.Equal("Prueba Uno", conflicto.Dato.Nombre);
    }

    [Fact]
    public async Task Cu02_ReferenciaAusente_RechazaLaEntrada()
    {
        var handler = new RegistrarDonadorHandler(new DonadoresEnMemoria());
        var error = await Assert.ThrowsAsync<EntradaInvalida>(() =>
            handler.Handle(new RegistrarDonador(" ", "Prueba Uno"), CancellationToken.None));

        Assert.Equal("referencia", error.Campo);
    }

    [Fact]
    public async Task Cu03_DistingueHistorialVacioYDonadorInexistente()
    {
        var repositorio = new DonadoresEnMemoria();
        var nuevo = repositorio.RegistrarOLocalizar("NUEVO", "Prueba Dos");
        var handler = new ConsultarHistorialDonadorHandler(repositorio);
        var existente = await handler.Handle(new ConsultarHistorialDonador(nuevo.Dato.Uid), CancellationToken.None);
        var ausente = await handler.Handle(new ConsultarHistorialDonador(Guid.Empty), CancellationToken.None);
        var sembrado = await handler.Handle(
            new ConsultarHistorialDonador(Guid.Parse("50000000-0000-4000-8000-000000000001")), CancellationToken.None);

        Assert.NotNull(existente);
        Assert.Empty(existente.Eventos);
        Assert.Null(ausente);
        Assert.NotNull(sembrado);
        Assert.Single(sembrado.Eventos);
    }

    [Fact]
    public async Task Cu15_FiltraYCuentaEstados()
    {
        var handler = new ConsultarInventarioHandler(new BancoSangreEnMemoria(TimeProvider.System));
        var inventario = await handler.Handle(new ConsultarInventario("eritrocitos", null), CancellationToken.None);
        var filtrado = await handler.Handle(new ConsultarInventario(null, "reservada"), CancellationToken.None);
        var vacio = await handler.Handle(new ConsultarInventario("INEXISTENTE", null), CancellationToken.None);
        var error = await Assert.ThrowsAsync<EntradaInvalida>(() =>
            handler.Handle(new ConsultarInventario(null, "desconocido"), CancellationToken.None));

        Assert.Equal(new ResumenInventario(1, 1, 1), inventario.Conteo);
        Assert.Single(filtrado.Unidades);
        Assert.Equal(new ResumenInventario(0, 1, 0), filtrado.Conteo);
        Assert.Empty(vacio.Unidades);
        Assert.Equal("estado", error.Campo);
    }

    [Fact]
    public async Task Cu21_ReenvioEsIdempotenteYElIdDeOrigenEsLocalAlModulo()
    {
        var handler = new RecibirSolicitudHandler(new BancoSangreEnMemoria(TimeProvider.System));
        var entrada = new NuevaSolicitud(Guid.Parse("20000000-0000-4000-8000-000000000001"), Guid.Parse("30000000-0000-4000-8000-000000000001"), "PLASMA_FRESCO_CONGELADO", 2, "urgente");
        var creacion = await handler.Handle(new RecibirSolicitud("urgencias", entrada), CancellationToken.None);
        var reenvio = await handler.Handle(new RecibirSolicitud("urgencias", entrada), CancellationToken.None);
        var otroModulo = await handler.Handle(new RecibirSolicitud("quirofano", entrada), CancellationToken.None);
        var conflicto = await handler.Handle(
            new RecibirSolicitud("urgencias", entrada with { Cantidad = 3 }), CancellationToken.None);

        Assert.Equal(EstadoRegistro.Creado, creacion.Estado);
        Assert.Equal(EstadoRegistro.Existente, reenvio.Estado);
        Assert.Equal(creacion.Dato, reenvio.Dato);
        Assert.NotEqual(creacion.Dato.Folio, otroModulo.Dato.Folio);
        Assert.Equal(EstadoRegistro.Conflicto, conflicto.Estado);
        Assert.Equal(2, conflicto.Dato.Solicitadas);
    }

    [Fact]
    public async Task Cu21_CantidadInvalida_RechazaLaEntrada()
    {
        var handler = new RecibirSolicitudHandler(new BancoSangreEnMemoria(TimeProvider.System));
        var entrada = new NuevaSolicitud(Guid.Parse("20000000-0000-4000-8000-000000000001"), Guid.Parse("30000000-0000-4000-8000-000000000001"), "PLASMA_FRESCO_CONGELADO", 0, "urgente");
        var error = await Assert.ThrowsAsync<EntradaInvalida>(() =>
            handler.Handle(new RecibirSolicitud("urgencias", entrada), CancellationToken.None));

        Assert.Equal("cantidad", error.Campo);
    }

    [Fact]
    public async Task Cu22_SoloElModuloEmisorPuedeConsultarSuFolio()
    {
        var repositorio = new BancoSangreEnMemoria(TimeProvider.System);
        var nueva = new DatosSolicitud(Guid.Parse("20000000-0000-4000-8000-000000000001"), Guid.Parse("30000000-0000-4000-8000-000000000001"), "PLASMA_FRESCO_CONGELADO", 2, "URGENTE", null);
        var registrada = repositorio.Registrar("urgencias", nueva);
        var handler = new ConsultarSolicitudHandler(repositorio);

        var propia = await handler.Handle(new ConsultarSolicitud("urgencias", registrada.Dato.Folio), CancellationToken.None);
        var ajena = await handler.Handle(new ConsultarSolicitud("quirofano", registrada.Dato.Folio), CancellationToken.None);

        Assert.NotNull(propia);
        Assert.Equal("recibida", propia.Estado);
        Assert.Equal(2, propia.PendientesDeEntrega);
        Assert.Equal(0, propia.Entregadas);
        Assert.Null(ajena);
    }
}
