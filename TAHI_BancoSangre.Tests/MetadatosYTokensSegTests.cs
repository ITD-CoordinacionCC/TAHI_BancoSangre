using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Tokens;
using TAHI_BancoSangre.Api.Integracion;

namespace TAHI_BancoSangre.Tests;

public sealed class MetadatosYTokensSegTests
{
    private const string Emisor = "hospital-seguridad";
    private static readonly Uri Endpoint = new("https://seg.example.test/connect/token");

    [Fact]
    public async Task CargaLasClavesDelEmisorConfigurado()
    {
        using var rsa = RSA.Create(2048);
        var publica = JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(rsa.ExportParameters(false)) { KeyId = "k1" });
        var documentos = new DocumentosSeg(Emisor, "https://seg.example.test/jwks", JsonSerializer.Serialize(new { keys = new[] { publica } }));
        var perfil = CrearPerfil();

        var metadatos = await new MetadatosSeg(perfil).GetConfigurationAsync(perfil.Metadatos.AbsoluteUri, documentos, default);

        Assert.Equal(Emisor, metadatos.Issuer);
        Assert.Equal("k1", Assert.Single(metadatos.SigningKeys).KeyId);
        Assert.Equal(2, documentos.Solicitudes.Count);
    }

    [Theory]
    [InlineData("otro-emisor", "https://seg.example.test/jwks")]
    [InlineData(Emisor, "http://seg.example.test/jwks")]
    public async Task RechazaElDescubrimientoAntesDeSolicitarClaves(string emisor, string jwks)
    {
        var perfil = CrearPerfil();
        var documentos = new DocumentosSeg(emisor, jwks, "{}");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new MetadatosSeg(perfil).GetConfigurationAsync(perfil.Metadatos.AbsoluteUri, documentos, default));
        Assert.Single(documentos.Solicitudes);
    }

    [Fact]
    public async Task ComparteElTokenEntreLlamadasYLoRenuevaAntesDeVencer()
    {
        var reloj = new Reloj();
        var emitidos = 0;
        using var transporte = new Transporte(async (peticion, token) =>
        {
            Assert.Equal(Endpoint, peticion.RequestUri);
            Assert.Null(peticion.Headers.Authorization);
            var formulario = await peticion.Content!.ReadAsStringAsync(token);
            Assert.Contains("grant_type=client_credentials", formulario);
            Assert.Contains("client_id=bs-almacen", formulario);
            Assert.Contains("client_secret=secreto%26prueba", formulario);
            var numero = Interlocked.Increment(ref emitidos);
            await Task.Yield();
            return Responder(HttpStatusCode.OK, JsonSerializer.Serialize(new
            {
                access_token = $"token-{numero}", token_type = "Bearer", expires_in = 3600
            }));
        });
        using var proveedor = new TokensServicioSeg(new Fabrica(transporte), new(Endpoint, "bs-almacen", "secreto&prueba"), reloj);

        var concurrentes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => proveedor.ObtenerAsync(default)));
        Assert.All(concurrentes, token => Assert.Equal("token-1", token));
        Assert.Equal(1, emitidos);

        reloj.Ahora = reloj.Ahora.AddSeconds(3570);
        Assert.Equal("token-2", await proveedor.ObtenerAsync(default));
        Assert.Equal(2, emitidos);
    }

    [Theory]
    [InlineData(401, "{\"error\":\"invalid_client\"}")]
    [InlineData(200, "{\"access_token\":\"token\",\"token_type\":\"Bearer\"}")]
    [InlineData(200, "{\"access_token\":\"token\",\"token_type\":\"Bearer\",\"expires_in\":0}")]
    [InlineData(200, "malformado")]
    public async Task RechazaRespuestasSinUnTokenUtilizable(int estado, string cuerpo)
    {
        using var transporte = new Transporte((_, _) => Task.FromResult(Responder((HttpStatusCode)estado, cuerpo)));
        using var proveedor = new TokensServicioSeg(new Fabrica(transporte), new(Endpoint, "bs-almacen", "ficticio"), new Reloj());
        await Assert.ThrowsAsync<HttpRequestException>(() => proveedor.ObtenerAsync(default));
    }

    [Fact]
    public async Task CredencialDeAlmacenSoloSaleAlOrigenConfigurado()
    {
        var destino = new Uri("https://almacen.example.test");
        var llamadasSeg = 0;
        using var seg = new Transporte((_, _) =>
        {
            llamadasSeg++;
            return Task.FromResult(Responder(HttpStatusCode.OK, "{\"access_token\":\"ficticio\",\"token_type\":\"Bearer\",\"expires_in\":3600}"));
        });
        using var tokens = new TokensServicioSeg(new Fabrica(seg), new(Endpoint, "bs-almacen", "demo"), new Reloj());
        var envio = new Transporte((peticion, _) =>
        {
            Assert.Equal("almacen.example.test", peticion.RequestUri?.Host);
            Assert.Equal("Bearer", peticion.Headers.Authorization?.Scheme);
            Assert.Equal("ficticio", peticion.Headers.Authorization?.Parameter);
            return Task.FromResult(Responder(HttpStatusCode.Forbidden, "{}"));
        });
        using var cliente = new HttpClient(new AutorizacionAlmacenSeg(tokens, destino) { InnerHandler = envio })
            { BaseAddress = destino };

        await Assert.ThrowsAsync<HttpRequestException>(() => cliente.GetAsync("https://otro.example.test"));
        Assert.Equal(0, llamadasSeg);
        using var respuesta = await cliente.GetAsync("/api/inventario");
        Assert.Equal(HttpStatusCode.Forbidden, respuesta.StatusCode);
        Assert.Equal(1, llamadasSeg);
    }

    private static PerfilSeg CrearPerfil()
    {
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seguridad:Url"] = "https://seg.example.test"
        }).Build();
        return new(configuracion.GetSection("Seguridad"), desarrollo: false);
    }

    private static HttpResponseMessage Responder(HttpStatusCode estado, string json) =>
        new(estado) { Content = new StringContent(json) };

    private sealed class Reloj : TimeProvider
    {
        internal DateTimeOffset Ahora { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Ahora;
    }

    private sealed class Transporte(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> enviar) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            enviar(request, cancellationToken);
    }

    private sealed class Fabrica(HttpMessageHandler transporte) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(transporte, disposeHandler: false);
    }

    private sealed class DocumentosSeg(string emisor, string urlJwks, string claves) : IDocumentRetriever
    {
        internal List<string> Solicitudes { get; } = [];

        public Task<string> GetDocumentAsync(string address, CancellationToken cancel)
        {
            Solicitudes.Add(address);
            return Task.FromResult(address == urlJwks ? claves : JsonSerializer.Serialize(new { issuer = emisor, jwks_uri = urlJwks }));
        }
    }
}
