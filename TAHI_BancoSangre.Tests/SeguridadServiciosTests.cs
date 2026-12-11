using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using MediatR;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using TAHI_BancoSangre.Api.Integracion;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Tests;

public sealed class SeguridadServiciosTests
{
    private const string Url = "https://identidad.example.test";
    private const string Emisor = "hospital-seguridad";
    private const string Audiencia = "hospital-api";
    private static readonly Guid Entrega = Guid.Parse("4bc71900-f16a-4c29-9b1d-68a7d310cc67");
    private static readonly Guid Acuse = Guid.Parse("4bc71900-f16a-4c29-9b1d-68a7d310cc68");

    [Fact]
    public async Task LaComposicionDeProduccionPublicaIntegracionSinRutasDeDemo()
    {
        await using var app = AplicacionWeb.Crear(new WebApplicationOptions
        {
            EnvironmentName = "Production",
            Args =
            [
                "--Integracion:Habilitada=true",
                "--Seguridad:Url=" + Url,
                "--Integracion:Servicios:urgencias:ClientId=cliente-urgencias",
                "--Integracion:Servicios:urgencias:Modulo=urgencias",
                "--Integracion:Servicios:urgencias:ModuloSeg=URG",
                "--Integracion:Servicios:urgencias:ActorUid=" + Acuse,
                "--Integracion:Servicios:urgencias:Permisos:0=" + SeguridadServicios.Recibir,
                "--ConnectionStrings:BancoSangre=Server=example.invalid;Database=BancoSangreDb;Integrated Security=true"
            ]
        });
        var rutas = ((IEndpointRouteBuilder)app).DataSources.SelectMany(fuente => fuente.Endpoints)
            .OfType<RouteEndpoint>().Select(ruta => ruta.RoutePattern.RawText ?? "").ToArray();

        Assert.Contains("/api/v1/entregas/{folioEntrega}/recepciones", rutas);
        Assert.DoesNotContain(rutas, ruta => ruta.StartsWith("/api/demo", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("sin-token", HttpStatusCode.Unauthorized)]
    [InlineData("firma-ajena", HttpStatusCode.Unauthorized)]
    [InlineData("audiencia-ajena", HttpStatusCode.Unauthorized)]
    [InlineData("emisor-ajeno", HttpStatusCode.Unauthorized)]
    [InlineData("expirado", HttpStatusCode.Unauthorized)]
    [InlineData("aun-no-vigente", HttpStatusCode.Unauthorized)]
    [InlineData("tipo-ajeno", HttpStatusCode.Unauthorized)]
    [InlineData("algoritmo-ajeno", HttpStatusCode.Unauthorized)]
    [InlineData("sujeto-ajeno", HttpStatusCode.Forbidden)]
    [InlineData("cliente-distinto", HttpStatusCode.Forbidden)]
    [InlineData("cliente-duplicado", HttpStatusCode.Forbidden)]
    [InlineData("modulo-ajeno", HttpStatusCode.Forbidden)]
    [InlineData("personal", HttpStatusCode.Forbidden)]
    [InlineData("solo-lectura", HttpStatusCode.Forbidden)]
    [InlineData("http", HttpStatusCode.Forbidden)]
    public async Task ProtegeLaRecepcionAntesDeInvocarElCasoDeUso(string escenario, HttpStatusCode esperado)
    {
        using var clave = RSA.Create(2048);
        using var ajena = RSA.Create(2048);
        var registro = new RecepcionEspia();
        await using var app = await CrearApi(clave, registro,
            permiso: escenario == "solo-lectura" ? SeguridadServicios.Leer : SeguridadServicios.Recibir);
        using var cliente = app.GetTestClient();
        cliente.BaseAddress = new Uri(escenario == "http" ? "http://localhost" : "https://localhost");
        if (escenario != "sin-token")
        {
            var jwt = Emitir(escenario == "firma-ajena" ? ajena : clave, escenario);
            cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        }
        cliente.DefaultRequestHeaders.Add("X-Servicio-Simulado", "quirofano");

        using var respuesta = await EnviarRecepcion(cliente);

        Assert.Equal(esperado, respuesta.StatusCode);
        Assert.Null(registro.Datos);
    }

    [Fact]
    public async Task UsaElModuloFirmadoAunqueLaPeticionDeclareOtro()
    {
        using var clave = RSA.Create(2048);
        var registro = new RecepcionEspia();
        await using var app = await CrearApi(clave, registro);
        using var cliente = app.GetTestClient();
        cliente.BaseAddress = new Uri("https://localhost");
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Emitir(clave, "valido"));
        cliente.DefaultRequestHeaders.Add("X-Servicio-Simulado", "quirofano");

        using var respuesta = await EnviarRecepcion(cliente);

        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        Assert.Equal("urgencias", registro.Datos?.Modulo);
        Assert.Equal(0, registro.Datos?.Unidades?.Length);
        Assert.Contains(Acuse.ToString(), await respuesta.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task HemovigilanciaExigeSuPermisoYUsaElModuloAutenticado()
    {
        using var clave = RSA.Create(2048);
        var recepcion = new RecepcionEspia();
        var evento = new EventoEspia();
        await using var app = await CrearApi(clave, recepcion, evento);
        using var cliente = app.GetTestClient();
        cliente.BaseAddress = new Uri("https://localhost");
        cliente.DefaultRequestHeaders.Add("X-Servicio-Simulado", "quirofano");
        var datos = new { idOperacionOrigen = Guid.NewGuid(), descripcion = "Evento ficticio", folioEntrega = $"ENT-{Entrega:N}" };

        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Emitir(clave, "valido"));
        using var denegada = await cliente.PostAsJsonAsync("/api/v1/reportes-eventos", datos);
        Assert.Equal(HttpStatusCode.Forbidden, denegada.StatusCode);
        Assert.Null(evento.Datos);

        await using var appAutorizada = await CrearApi(clave, recepcion, evento, SeguridadServicios.ReportarEvento);
        using var clienteAutorizado = appAutorizada.GetTestClient();
        clienteAutorizado.BaseAddress = new Uri("https://localhost");
        clienteAutorizado.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Emitir(clave, "valido"));
        using var respuesta = await clienteAutorizado.PostAsJsonAsync("/api/v1/reportes-eventos", datos);
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        Assert.Equal("urgencias", evento.Datos?.Modulo);
        Assert.Equal(datos.folioEntrega, evento.Datos?.FolioEntrega);
    }

    [Theory]
    [InlineData(true, "127.0.0.1", "localhost", HttpStatusCode.Created)]
    [InlineData(true, "192.0.2.10", "localhost", HttpStatusCode.Forbidden)]
    [InlineData(true, "127.0.0.1", "servicio.example.test", HttpStatusCode.Forbidden)]
    [InlineData(false, "127.0.0.1", "localhost", HttpStatusCode.Forbidden)]
    public async Task HttpSoloEnLoopbackConLaboratorioHabilitado(bool laboratorio, string ip, string host,
        HttpStatusCode esperado)
    {
        using var clave = RSA.Create(2048);
        var registro = new RecepcionEspia();
        await using var app = await CrearApi(clave, registro, laboratorio: laboratorio, ip: IPAddress.Parse(ip));
        using var cliente = app.GetTestClient();
        cliente.BaseAddress = new Uri($"http://{host}");
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Emitir(clave, "valido"));
        using var respuesta = await EnviarRecepcion(cliente);
        Assert.Equal(esperado, respuesta.StatusCode);
    }

    [Theory]
    [InlineData(false, "http://localhost:5089")]
    [InlineData(true, "http://servicio.example.test")]
    public void RechazaConfiguracionHttpFueraDelLaboratorio(bool desarrollo, string url)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seguridad:Url"] = url,
            ["Seguridad:PermitirHttpLaboratorio"] = "true"
        }).Build();
        Assert.Throws<InvalidOperationException>(() => new PerfilSeg(config.GetSection("Seguridad"), desarrollo));
    }

    private static async Task<WebApplication> CrearApi(RSA clave, RecepcionEspia recepcion, EventoEspia? evento = null,
        string permiso = SeguridadServicios.Recibir, bool laboratorio = false, IPAddress? ip = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seguridad:Url"] = laboratorio ? "http://localhost:5089" : Url,
            ["Seguridad:PermitirHttpLaboratorio"] = laboratorio.ToString(),
            ["Integracion:Servicios:urgencias:ClientId"] = "cliente-urgencias",
            ["Integracion:Servicios:urgencias:Modulo"] = "urgencias",
            ["Integracion:Servicios:urgencias:ModuloSeg"] = "URG",
            ["Integracion:Servicios:urgencias:Permisos:0"] = permiso,
            ["Integracion:Servicios:urgencias:ActorUid"] = Acuse.ToString()
        });
        var seguridad = new SeguridadServicios(builder.Configuration, desarrollo: laboratorio);
        seguridad.Registrar(builder.Services);
        builder.Services.PostConfigure<JwtBearerOptions>(SeguridadServicios.Esquema, opciones =>
        {
            var metadatos = new OpenIdConnectConfiguration { Issuer = Emisor };
            metadatos.SigningKeys.Add(new RsaSecurityKey(clave) { KeyId = "clave-prueba" });
            opciones.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadatos);
        });
        builder.Services.AddMediatR(options => options.RegisterServicesFromAssemblyContaining<SeguridadServiciosTests>());
        builder.Services.AddSingleton<IRequestHandler<ConfirmarRecepcionPorEntrega, RecepcionRegistrada>>(recepcion);
        builder.Services.AddSingleton<IRequestHandler<ReportarEventoAdverso, Registro<Guid>>>(
            evento ?? new EventoEspia());
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter(SeguridadServicios.Limite,
            limite => { limite.PermitLimit = 60; limite.Window = TimeSpan.FromMinutes(1); }));

        var app = builder.Build();
        if (ip is not null) app.Use(async (contexto, siguiente) =>
        {
            contexto.Connection.RemoteIpAddress = ip;
            await siguiente(contexto);
        });
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();
        app.MapearIntegracionHospitalaria(seguridad);
        await app.StartAsync();
        return app;
    }

    private static Task<HttpResponseMessage> EnviarRecepcion(HttpClient cliente) =>
        cliente.PostAsJsonAsync($"/api/v1/entregas/ENT-{Entrega:N}/recepciones",
            new { idOperacionOrigen = Guid.NewGuid(), unidadesRecibidas = Array.Empty<Guid>(), observacion = "Prueba" });

    private static string Emitir(RSA clave, string escenario)
    {
        var ahora = DateTime.UtcNow;
        var claims = new List<Claim>
        {
            new Claim("sub", escenario == "sujeto-ajeno" ? "otro-cliente" : "cliente-urgencias"),
            new Claim("client_id", escenario is "sujeto-ajeno" or "cliente-distinto" ? "otro-cliente" : "cliente-urgencias"),
            new Claim("modulo", escenario == "modulo-ajeno" ? "QX" : "URG"),
            new Claim("rol", escenario == "personal" ? "BS_MEDICO" : "SERVICIO")
        };
        // Un scope del token no concede permisos que el registro local no otorgó.
        if (escenario == "solo-lectura") claims.Add(new("scope", SeguridadServicios.Recibir));
        if (escenario == "cliente-duplicado") claims.Add(new("client_id", "otro-cliente"));
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = escenario == "emisor-ajeno" ? "https://otro.example.test" : Emisor,
            Audience = escenario == "audiencia-ajena" ? "otra-api" : Audiencia,
            Subject = new ClaimsIdentity(claims),
            TokenType = escenario == "tipo-ajeno" ? "at+jwt" : "JWT",
            IssuedAt = ahora.AddMinutes(-10),
            NotBefore = escenario == "aun-no-vigente" ? ahora.AddMinutes(2) : ahora.AddMinutes(-10),
            Expires = escenario == "expirado" ? ahora.AddMinutes(-5) : ahora.AddMinutes(5),
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(clave) { KeyId = "clave-prueba" },
                escenario == "algoritmo-ajeno" ? SecurityAlgorithms.RsaSha384 : SecurityAlgorithms.RsaSha256)
        };
        return new JwtSecurityTokenHandler().CreateEncodedJwt(descriptor);
    }

    private sealed class RecepcionEspia : IRequestHandler<ConfirmarRecepcionPorEntrega, RecepcionRegistrada>
    {
        public ConfirmarRecepcionPorEntrega? Datos { get; private set; }

        public Task<RecepcionRegistrada> Handle(ConfirmarRecepcionPorEntrega request, CancellationToken cancellationToken)
        {
            Datos = request;
            return Task.FromResult(new RecepcionRegistrada(Acuse, true));
        }
    }

    private sealed class EventoEspia : IRequestHandler<ReportarEventoAdverso, Registro<Guid>>
    {
        public ReportarEventoAdverso? Datos { get; private set; }

        public Task<Registro<Guid>> Handle(ReportarEventoAdverso request,
            CancellationToken cancellationToken)
        {
            Datos = request;
            return Task.FromResult(new Registro<Guid>(EstadoRegistro.Creado, Acuse));
        }
    }
}
