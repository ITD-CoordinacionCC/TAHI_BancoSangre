using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Donadores;
using TAHI_BancoSangre.Infraestructura.SqlServer;

namespace TAHI_BancoSangre.Tests;

public sealed class DonadoresSqlTemporalTests
{
    [SoloSqlTemporal]
    public async Task ConservaLosUidsDelDonadorLaEvaluacionYLaExtraccionYRechazaUnaEvaluacionNoElegible()
    {
        var cadena = Environment.GetEnvironmentVariable("BANCO_SANGRE_TEST_ALMACEN_SQL")!;
        if (!new SqlConnectionStringBuilder(cadena).InitialCatalog.StartsWith("BancoSangreFase4_", StringComparison.Ordinal))
            throw new InvalidOperationException("Esta prueba solo admite la base temporal de integración.");

        var donadores = new DonadoresSqlServer(cadena, Guid.NewGuid());
        var registro = new RegistrarDonadorHandler(donadores);
        var consulta = new ConsultarHistorialDonadorHandler(donadores);
        var referencia = $"TEST-{Guid.NewGuid():N}";
        var primera = await registro.Handle(new(referencia, "Donador de prueba"), default);
        var repetida = await registro.Handle(new(referencia, "Donador de prueba"), default);
        var conflicto = await registro.Handle(new(referencia, "Otro nombre"), default);
        Assert.Equal(EstadoRegistro.Creado, primera.Estado);
        Assert.Equal(EstadoRegistro.Existente, repetida.Estado);
        Assert.Equal(primera.Dato.Uid, repetida.Dato.Uid);
        Assert.Equal(EstadoRegistro.Conflicto, conflicto.Estado);

        var uid = primera.Dato.Uid;
        var ahora = DateTimeOffset.UtcNow;
        var proceso = new ProcesoDonadorSqlServer(cadena, Guid.NewGuid());
        var evaluacion = new EvaluarDonadorHandler(proceso, new Reloj(ahora.AddMinutes(-20)));
        var diferida = await evaluacion.Handle(new(uid, "DEFERRED", "Motivo de prueba"), default);
        var extraccion = new RegistrarExtraccionHandler(proceso, new Reloj(ahora));
        var datos = new RegistrarExtraccion(uid, diferida, "COMPLETED", ahora.AddMinutes(-5), ahora.AddMinutes(-1), null, null);
        await Assert.ThrowsAsync<ConflictoSuministro>(() => extraccion.Handle(datos, default));

        var nuevaEvaluacion = new EvaluarDonadorHandler(proceso, new Reloj(ahora.AddMinutes(-10)));
        var elegible = await nuevaEvaluacion.Handle(new(uid, "ELIGIBLE", null), default);
        var donacion = await extraccion.Handle(datos with { EvaluacionUid = elegible }, default);
        await Assert.ThrowsAsync<ConflictoSuministro>(() => extraccion.Handle(datos with { EvaluacionUid = elegible }, default));

        var historial = await consulta.Handle(new(uid), default);
        Assert.NotNull(historial);
        Assert.Equal(uid, historial.Donador.Uid);
        Assert.Collection(historial.Eventos,
            evento => { Assert.Equal<Guid?>(donacion, evento.Uid); Assert.Equal("COMPLETED", evento.Codigo); },
            evento => { Assert.Equal<Guid?>(elegible, evento.Uid); Assert.Equal("ELIGIBLE", evento.Codigo); },
            evento => { Assert.Equal<Guid?>(diferida, evento.Uid); Assert.Equal("DEFERRED", evento.Codigo); });
        Assert.Null(await consulta.Handle(new(Guid.NewGuid()), default));
    }

    private sealed class Reloj(DateTimeOffset ahora) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ahora;
    }
}
