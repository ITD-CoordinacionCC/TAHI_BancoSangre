using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TAHI_BancoSangre.Api.Integracion;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Almacen;
using TAHI_BancoSangre.Aplicacion.Inventario;
using TAHI_BancoSangre.Aplicacion.Solicitudes;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Tests;

public sealed class PermisosPersonalTests
{
    private const string Base = "/api/personal";
    private static readonly Guid Uid = Guid.Parse("20000000-0000-4000-8000-000000000001");
    private static readonly string Folio = $"SOL-{Uid:N}";

    [Theory]
    [InlineData("BS_MEDICO", true, false, false)]
    [InlineData("BS_PERSONAL_BANCO", false, true, false)]
    [InlineData("BS_ADMIN", false, false, true)]
    public async Task CadaRolPuedeUsarSoloLasOperacionesAsignadas(string rol, bool medico, bool banco, bool admin)
    {
        await using var app = await CrearApi();
        using var cliente = app.GetTestClient();
        cliente.BaseAddress = new Uri("https://localhost");
        await Autenticar(cliente, rol);
        var sesion = await cliente.GetFromJsonAsync<Sesion>($"{Base}/sesion");
        Assert.NotNull(sesion);
        Assert.Contains("consulta-inventario", sesion.Capacidades);
        Assert.Equal(medico, sesion.Capacidades.Contains("revision-clinica"));
        Assert.Equal(banco, sesion.Capacidades.Contains("despacho"));
        Assert.Equal(admin, sesion.Capacidades.Contains("confirmar-requisicion"));

        await Verificar(cliente, HttpMethod.Get, "inventario", 200, true, sesion.TokenCsrf);
        await Verificar(cliente, HttpMethod.Get, "solicitudes/pendientes", 200, banco || medico, sesion.TokenCsrf);
        await Verificar(cliente, HttpMethod.Post, $"solicitudes/{Folio}/revision", 204, medico, sesion.TokenCsrf,
            new { operacionUid = Guid.NewGuid(), decision = "ACEPTAR", prioridad = "NORMAL", motivo = "Prueba" });
        await Verificar(cliente, HttpMethod.Post, $"inventario/unidades/{Uid}/traslados", 204, banco, sesion.TokenCsrf,
            new { origenUid = Guid.NewGuid(), destinoUid = Guid.NewGuid(), operacionUid = Guid.NewGuid(), motivo = "Prueba" });
        await Verificar(cliente, HttpMethod.Post, $"solicitudes/{Folio}/entregas", 201, banco, sesion.TokenCsrf,
            new { uidOperacionOrigen = Guid.NewGuid(), unidades = new[] { Uid } });
        await Verificar(cliente, HttpMethod.Get, "reportes/consumo?desde=2026-12-08T00:00:00Z&hasta=2026-12-10T00:00:00Z",
            200, admin, sesion.TokenCsrf);
        await Verificar(cliente, HttpMethod.Get, "almacen/insumos/PRUEBA", 200, admin || banco, sesion.TokenCsrf);
        await Verificar(cliente, HttpMethod.Put, $"almacen/borradores/{Uid}", 200, banco, sesion.TokenCsrf,
            new { areaSolicitanteId = Uid, prioridad = "NORMAL", partidas = Array.Empty<object>() });
        await Verificar(cliente, HttpMethod.Post, $"almacen/borradores/{Uid}/confirmacion", 200, admin, sesion.TokenCsrf);

        Assert.DoesNotContain(app.Services.GetRequiredService<OperacionesFicticias>().Actores, actor => actor != Uid);
    }

    [Fact]
    public async Task ElEntornoCompartidoRequiereUnaMatrizYDeniegaOperacionesSinAsignacion()
    {
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection().Build();
        Assert.Throws<InvalidOperationException>(() => new PermisosPersonal(configuracion.GetSection("Permisos")));
        await using var app = await CrearApi(laboratorio: false);
        using var cliente = app.GetTestClient();
        cliente.BaseAddress = new Uri("https://localhost");
        await Autenticar(cliente, "BS_ADMIN");
        var sesion = await cliente.GetFromJsonAsync<Sesion>($"{Base}/sesion");
        Assert.NotNull(sesion);
        Assert.Equal(["reportes"], sesion.Capacidades);
        await Verificar(cliente, HttpMethod.Get, "inventario", 200, false, sesion.TokenCsrf);
        await Verificar(cliente, HttpMethod.Get, "reportes/consumo?desde=2026-12-08T00:00:00Z&hasta=2026-12-10T00:00:00Z",
            200, true, sesion.TokenCsrf);
    }

    [Fact]
    public async Task RechazaFaltaDeCsrfAntesDeDespachar()
    {
        await using var app = await CrearApi();
        using var cliente = app.GetTestClient();
        cliente.BaseAddress = new Uri("https://localhost");
        await Autenticar(cliente, "BS_PERSONAL_BANCO");
        using var respuesta = await cliente.PostAsJsonAsync($"{Base}/solicitudes/{Folio}/entregas",
            new { uidOperacionOrigen = Guid.NewGuid(), unidades = new[] { Uid } });
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Empty(app.Services.GetRequiredService<OperacionesFicticias>().Actores);
    }

    [Fact]
    public async Task LosHeadersDeSimulacionNoConcedenAcceso()
    {
        await using var app = await CrearApi();
        using var cliente = app.GetTestClient();
        cliente.BaseAddress = new Uri("https://localhost");
        cliente.DefaultRequestHeaders.Add("X-Servicio-Simulado", "banco-sangre");
        cliente.DefaultRequestHeaders.Add("personalUuid", Uid.ToString());
        using var respuesta = await cliente.GetAsync($"{Base}/inventario");
        Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
        await Autenticar(cliente, "SERVICIO");
        using var servicio = await cliente.GetAsync($"{Base}/inventario");
        Assert.Equal(HttpStatusCode.Forbidden, servicio.StatusCode);
        Assert.Empty(app.Services.GetRequiredService<OperacionesFicticias>().Actores);
    }

    private static async Task Verificar(HttpClient cliente, HttpMethod metodo, string ruta, int exito, bool autorizado,
        string csrf, object? cuerpo = null)
    {
        using var mensaje = new HttpRequestMessage(metodo, $"{Base}/{ruta}");
        mensaje.Headers.Add("X-BS-CSRF", csrf);
        if (cuerpo is not null) mensaje.Content = JsonContent.Create(cuerpo);
        using var respuesta = await cliente.SendAsync(mensaje);
        Assert.Equal((HttpStatusCode)(autorizado ? exito : 403), respuesta.StatusCode);
    }

    private static async Task Autenticar(HttpClient cliente, string rol)
    {
        using var respuesta = await cliente.PostAsync($"/prueba/{rol}", null);
        respuesta.EnsureSuccessStatusCode();
        GuardarCookies(cliente, respuesta);
        using var sesion = await cliente.GetAsync($"{Base}/sesion");
        GuardarCookies(cliente, sesion);
    }

    private static void GuardarCookies(HttpClient cliente, HttpResponseMessage respuesta)
    {
        if (!respuesta.Headers.TryGetValues("Set-Cookie", out var cookies)) return;
        var previas = cliente.DefaultRequestHeaders.TryGetValues("Cookie", out var actual) ? actual : [];
        var nuevas = previas.Concat(cookies.Select(cookie => cookie.Split(';', 2)[0])).ToArray();
        cliente.DefaultRequestHeaders.Remove("Cookie");
        cliente.DefaultRequestHeaders.Add("Cookie", string.Join("; ", nuevas));
    }

    private static async Task<WebApplication> CrearApi(bool laboratorio = true)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seguridad:Url"] = "https://seg.example.test",
            ["Seguridad:Personal:UrlPublica"] = "https://localhost",
            ["Seguridad:Personal:ClientId"] = "prueba",
            ["Seguridad:Personal:ClientSecret"] = "ficticio",
            ["Permisos:reportes:0"] = "BS_ADMIN"
        });
        var seguridad = new SesionPersonalSeg(builder.Configuration, desarrollo: false);
        var matriz = new PermisosPersonal(builder.Configuration.GetSection("Permisos"), laboratorio);
        seguridad.Registrar(builder.Services, matriz);
        builder.Services.AddSingleton<OperacionesFicticias>();
        builder.Services.AddSingleton<ISender>(sp => sp.GetRequiredService<OperacionesFicticias>());
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter(SesionPersonalSeg.Limite,
            limite => { limite.PermitLimit = 60; limite.Window = TimeSpan.FromMinutes(1); }));
        var app = builder.Build();
        seguridad.UsarOrigen(app);
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();
        seguridad.Mapear(app, matriz, almacen: true);
        app.MapearOperacionesPersonal(almacen: true);
        app.MapPost("/prueba/{rol}", async (string rol, HttpContext contexto) =>
        {
            var claims = new[] { new Claim("sub", "usuario-ficticio"), new Claim(PermisosPersonal.ClaimActor, Uid.ToString()), new Claim("rol", rol) };
            var usuario = new ClaimsPrincipal(new ClaimsIdentity(claims, SesionPersonalSeg.Cookie, "sub", "rol"));
            await contexto.SignInAsync(SesionPersonalSeg.Cookie, usuario,
                new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(10) });
            return Results.NoContent();
        });
        await app.StartAsync();
        return app;
    }

    private sealed record Sesion(string TokenCsrf, string[] Capacidades);

    private sealed class OperacionesFicticias(IHttpContextAccessor accessor) : ISender
    {
        public List<Guid?> Actores { get; } = [];

        public Task<T> Send<T>(IRequest<T> solicitud, CancellationToken cancellationToken = default)
        {
            Actores.Add(PermisosPersonal.Actor(accessor.HttpContext!.User));
            object respuesta = solicitud switch
            {
                ConsultarInventario => new InventarioInterno(new(0, 0, 0), []),
                ConsultarColaSolicitudes => Array.Empty<SolicitudEnCola>(),
                RegistrarEntrega => new Registro<EntregaSuministro>(EstadoRegistro.Creado, new("ENT-PRUEBA", Folio, [Uid])),
                ConsultarConsumo => Array.Empty<ConsumoModulo>(),
                ConsultarInsumo => new ResultadoConsultaInsumo(EstadoConsultaInsumo.Confirmada, 0),
                GuardarBorradorRequisicion => Uid,
                ConfirmarRequisicion => new AcuseRequisicion(Uid, EstadoRequisicion.Registrada, Uid, "LAB"),
                _ => throw new NotSupportedException()
            };
            return Task.FromResult((T)respuesta);
        }

        public Task Send<T>(T solicitud, CancellationToken cancellationToken = default) where T : IRequest
        {
            Actores.Add(PermisosPersonal.Actor(accessor.HttpContext!.User));
            return Task.CompletedTask;
        }

        public Task<object?> Send(object request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public IAsyncEnumerable<T> CreateStream<T>(IStreamRequest<T> request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public IAsyncEnumerable<object?> CreateStream(object request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
