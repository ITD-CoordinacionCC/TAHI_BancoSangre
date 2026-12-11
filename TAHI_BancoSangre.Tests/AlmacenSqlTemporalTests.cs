using Microsoft.Data.SqlClient;
using System.Net;
using System.Text;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Almacen;
using TAHI_BancoSangre.Infraestructura.Almacen;
using TAHI_BancoSangre.Infraestructura.SqlServer;

namespace TAHI_BancoSangre.Tests;

public sealed class SoloSqlTemporalAttribute : FactAttribute
{
    public SoloSqlTemporalAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BANCO_SANGRE_TEST_ALMACEN_SQL")))
            Skip = "Requiere una base SQL temporal aislada del script de integración.";
    }
}

public sealed class AlmacenSqlTemporalTests
{
    [SoloSqlTemporal]
    public async Task AlertasSinCoincidenciasDevuelveListaVacia()
    {
        var cadena = Environment.GetEnvironmentVariable("BANCO_SANGRE_TEST_ALMACEN_SQL")!;
        var opciones = new SqlConnectionStringBuilder(cadena);
        if (!opciones.InitialCatalog.StartsWith("BancoSangreFase4_", StringComparison.Ordinal))
            throw new InvalidOperationException("Esta prueba solo admite la base temporal del script de integración.");
        var repositorio = new ControlOperativoSqlServer(cadena, Guid.NewGuid());
        var inicio = new DateTimeOffset(1900, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var resultado = await repositorio.AlertasAsync(inicio, inicio.AddHours(1), default);
        Assert.Empty(resultado);
    }

    [SoloSqlTemporal]
    public async Task CongelaReintentaYConservaElAcuseSinSobrescribirlo()
    {
        var cadena = Environment.GetEnvironmentVariable("BANCO_SANGRE_TEST_ALMACEN_SQL")!;
        var opciones = new SqlConnectionStringBuilder(cadena);
        if (!opciones.InitialCatalog.StartsWith("BancoSangreFase4_", StringComparison.Ordinal))
            throw new InvalidOperationException("Esta prueba solo admite la base temporal del script de integración.");
        var uid = Guid.NewGuid();
        var repositorio = new BorradoresRequisicionSqlServer(cadena, Guid.NewGuid());
        var guardar = new GuardarBorradorRequisicionHandler(repositorio);
        var entrada = new GuardarBorradorRequisicion(uid, Guid.NewGuid(), "NORMAL", [new("BOLSA", 5, "PZA")]);
        await guardar.Handle(entrada, default);

        var servicio = new AlmacenSimulado();
        using var cliente = new HttpClient(servicio) { BaseAddress = new Uri("http://almacen.test") };
        var envio = new EnvioRequisicionHttp(cliente);
        var confirmar = new ConfirmarRequisicionHandler(repositorio, envio);
        Assert.Equal(EstadoRequisicion.PendienteConfirmacion, (await confirmar.Handle(new(uid), default)).Estado);
        await Assert.ThrowsAsync<ConflictoSuministro>(() => guardar.Handle(entrada, default));
        var acuse = await confirmar.Handle(new(uid), default);
        Assert.Equal(EstadoRequisicion.Registrada, acuse.Estado);
        Assert.Equal("ALM-TEST", acuse.Folio);
        Assert.Equal(servicio.Peticiones[0], servicio.Peticiones[1]);
        Assert.Equal(acuse, await confirmar.Handle(new(uid), default));
        Assert.Equal(2, servicio.Peticiones.Count);

        var respuestaTardia = await repositorio.RegistrarResultadoAsync(uid,
            new ResultadoEnvioRequisicion(EstadoEnvioRequisicion.PendienteConfirmacion), default);
        Assert.Equal(acuse, respuestaTardia);
    }

    private sealed class AlmacenSimulado : HttpMessageHandler
    {
        public List<byte[]> Peticiones { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/api/solicitudes-insumos", request.RequestUri!.AbsolutePath);
            Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
            Peticiones.Add(await request.Content.ReadAsByteArrayAsync(token));
            if (Peticiones.Count == 1)
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($"{{\"id\":\"{Guid.NewGuid()}\",\"folio\":\"ALM-TEST\"}}", Encoding.UTF8, "application/json")
            };
        }
    }
}
