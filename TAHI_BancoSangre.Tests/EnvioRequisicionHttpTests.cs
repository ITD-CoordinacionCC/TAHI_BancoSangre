using System.Net;
using System.Net.Http.Headers;
using System.Text;
using TAHI_BancoSangre.Aplicacion.Almacen;
using TAHI_BancoSangre.Infraestructura.Almacen;

namespace TAHI_BancoSangre.Tests;

public sealed class EnvioRequisicionHttpTests
{
    private const string Json = "{\"borradorId\":\"b2222222-3333-4444-8555-666677778888\",\"moduloOrigen\":\"BS\"}";

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Created)]
    public async Task AcuseYReintentoConservanPeticion(HttpStatusCode codigo)
    {
        var uid = Guid.NewGuid();
        var enviadas = new List<byte[]>();
        using var http = Cliente(async request =>
        {
            Assert.Equal("/api/solicitudes-insumos", request.RequestUri!.AbsolutePath);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
            enviadas.Add(await request.Content.ReadAsByteArrayAsync());
            return new HttpResponseMessage(codigo) { Content = new StringContent($$"""{"id":"{{uid}}","folio":"ALM-123"}""") };
        });
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "token-de-prueba");
        var servicio = new EnvioRequisicionHttp(http);
        var guardada = Encoding.UTF8.GetBytes(Json);

        var primero = await servicio.EnviarAsync(guardada, CancellationToken.None);
        var segundo = await servicio.EnviarAsync(guardada, CancellationToken.None);

        Assert.Equal(EstadoEnvioRequisicion.Registrada, primero.Estado);
        Assert.Equal(uid, primero.Id);
        Assert.Equal("ALM-123", primero.Folio);
        Assert.Equal(primero, segundo);
        Assert.Equal(guardada, enviadas[0]);
        Assert.Equal(enviadas[0], enviadas[1]);
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task RechazoExplicitoRequiereRevision(HttpStatusCode codigo)
    {
        using var http = Cliente(_ => Task.FromResult(new HttpResponseMessage(codigo)));
        var resultado = await new EnvioRequisicionHttp(http).EnviarAsync(Encoding.UTF8.GetBytes(Json), CancellationToken.None);
        Assert.Equal(EstadoEnvioRequisicion.RequiereRevision, resultado.Estado);
        Assert.Equal((int)codigo, resultado.CodigoHttp);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.Created)]
    public async Task RespuestaInciertaPermanecePendiente(HttpStatusCode codigo)
    {
        using var http = Cliente(_ => Task.FromResult(new HttpResponseMessage(codigo) { Content = new StringContent("{}") }));
        var resultado = await new EnvioRequisicionHttp(http).EnviarAsync(Encoding.UTF8.GetBytes(Json), CancellationToken.None);
        Assert.Equal(EstadoEnvioRequisicion.PendienteConfirmacion, resultado.Estado);
        Assert.Null(resultado.Folio);
    }

    [Fact]
    public async Task TiempoAgotadoNoSeTrataComoRechazo()
    {
        using var http = Cliente(_ => throw new TaskCanceledException());
        var resultado = await new EnvioRequisicionHttp(http).EnviarAsync(Encoding.UTF8.GetBytes(Json), CancellationToken.None);
        Assert.Equal(EstadoEnvioRequisicion.PendienteConfirmacion, resultado.Estado);
    }

    [Fact]
    public async Task ErrorDeRedNoSeTrataComoRechazo()
    {
        using var http = Cliente(_ => throw new HttpRequestException("sin conexión"));
        var resultado = await new EnvioRequisicionHttp(http).EnviarAsync(Encoding.UTF8.GetBytes(Json), CancellationToken.None);
        Assert.Equal(EstadoEnvioRequisicion.PendienteConfirmacion, resultado.Estado);
    }

    [Fact]
    public async Task CancelacionDelLlamanteSePropaga()
    {
        using var cancelar = new CancellationTokenSource();
        using var http = Cliente(_ => { cancelar.Cancel(); throw new TaskCanceledException(); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new EnvioRequisicionHttp(http).EnviarAsync(Encoding.UTF8.GetBytes(Json), cancelar.Token));
    }

    [Fact]
    public async Task Cu42_RequisicionDeOtraAreaSeRechazaAntesDelHttp()
    {
        using var http = Cliente(_ => throw new InvalidOperationException("Se intentó enviar una requisición de otra área."));
        var peticion = Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new { areaSolicitanteId = Guid.NewGuid() }));
        var resultado = await new EnvioRequisicionHttp(http, Guid.NewGuid())
            .EnviarAsync(peticion, default);
        Assert.Equal(EstadoEnvioRequisicion.RequiereRevision, resultado.Estado);
    }

    private static HttpClient Cliente(Func<HttpRequestMessage, Task<HttpResponseMessage>> enviar) =>
        new(new Manejador(enviar)) { BaseAddress = new Uri("http://localhost:1234") };

    private sealed class Manejador(Func<HttpRequestMessage, Task<HttpResponseMessage>> enviar) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => enviar(request);
    }
}
