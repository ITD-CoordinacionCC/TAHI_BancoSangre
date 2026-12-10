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
    private const string Emisor = "https://identidad.example.test";
    private const string Audiencia = "banco-sangre";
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
                "--Integracion:Autoridad=" + Emisor,
                "--Integracion:Emisor=" + Emisor,
                "--Integracion:Audiencia=" + Audiencia,
                "--Integracion:Servicios:urgencias:Sujeto=cliente-urgencias",
                "--Integracion:Servicios:urgencias:ActorUid=" + Acuse,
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
    [InlineData("id-token", HttpStatusCode.Unauthorized)]
    [InlineData("sujeto-ajeno", HttpStatusCode.Forbidden)]
    [InlineData("solo-lectura", HttpStatusCode.Forbidden)]
    [InlineData("http", HttpStatusCode.Forbidden)]
    public async Task ProtegeLaRecepcionAntesDeInvocarElCasoDeUso(string escenario, HttpStatusCode esperado)
    {
        using var clave = RSA.Create(2048);
        using var ajena = RSA.Create(2048);
        var registro = new RecepcionEspia();
        await using var app = await CrearApi(clave, registro);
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

        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Emitir(clave, "hemovigilancia"));
        using var respuesta = await cliente.PostAsJsonAsync("/api/v1/reportes-eventos", datos);
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        Assert.Equal("urgencias", evento.Datos?.Modulo);
        Assert.Equal(datos.folioEntrega, evento.Datos?.FolioEntrega);
    }

    private static async Task<WebApplication> CrearApi(RSA clave, RecepcionEspia recepcion, EventoEspia? evento = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Integracion:Autoridad"] = Emisor,
            ["Integracion:Emisor"] = Emisor,
            ["Integracion:Audiencia"] = Audiencia,
            ["Integracion:Servicios:urgencias:Sujeto"] = "cliente-urgencias",
            ["Integracion:Servicios:urgencias:ActorUid"] = Acuse.ToString()
        });
        var seguridad = new SeguridadServicios(builder.Configuration.GetSection("Integracion"));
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
        var claims = new[]
        {
            new Claim("sub", escenario == "sujeto-ajeno" ? "otro-cliente" : "cliente-urgencias"),
            new Claim("scope", escenario switch
            {
                "solo-lectura" => SeguridadServicios.Leer,
                "hemovigilancia" => SeguridadServicios.ReportarEvento,
                _ => SeguridadServicios.Recibir
            })
        };
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = escenario == "emisor-ajeno" ? "https://otro.example.test" : Emisor,
            Audience = escenario == "audiencia-ajena" ? "otra-api" : Audiencia,
            Subject = new ClaimsIdentity(claims),
            TokenType = escenario == "id-token" ? "JWT" : "at+jwt",
            IssuedAt = ahora.AddMinutes(-10),
            NotBefore = ahora.AddMinutes(-10),
            Expires = escenario == "expirado" ? ahora.AddMinutes(-5) : ahora.AddMinutes(5),
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(clave) { KeyId = "clave-prueba" }, SecurityAlgorithms.RsaSha256)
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
