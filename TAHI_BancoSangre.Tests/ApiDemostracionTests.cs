using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;
using TAHI_BancoSangre.Aplicacion.Donadores;
using TAHI_BancoSangre.Aplicacion.Solicitudes;
using TAHI_BancoSangre.Dominio.Donadores;

namespace TAHI_BancoSangre.Tests;

public sealed class ApiDemostracionTests
{
    [Fact]
    public async Task RegistrarDonador_DevuelveUbicacionDeUnHistorialQueSePuedeConsultar()
    {
        await using var app = CrearHost();
        await app.StartAsync();
        using var cliente = CrearCliente(app);

        using var registro = await cliente.PostAsJsonAsync("/api/demo/donadores",
            new { Referencia = "PRUEBA-HTTP", Nombre = "Donador de prueba" });

        Assert.Equal(HttpStatusCode.Created, registro.StatusCode);
        var donador = await registro.Content.ReadFromJsonAsync<Donador>();
        Assert.NotNull(donador);
        var ubicacion = registro.Headers.Location;
        Assert.NotNull(ubicacion);
        Assert.Equal($"/api/demo/donadores/{donador.Uid}/historial", ubicacion.OriginalString);

        var historial = await cliente.GetFromJsonAsync<HistorialDonador>(ubicacion);
        Assert.NotNull(historial);
        Assert.Equal(donador, historial.Donador);
        Assert.Empty(historial.Eventos);

        using var ausente = await cliente.GetAsync($"/api/demo/donadores/{Guid.NewGuid()}/historial");
        Assert.Equal(HttpStatusCode.NotFound, ausente.StatusCode);
    }

    [Fact]
    public async Task Inventario_DevuelveConteoYEstadoFiltrados()
    {
        await using var app = CrearHost();
        await app.StartAsync();
        using var cliente = CrearCliente(app);

        var inventario = await cliente.GetFromJsonAsync<JsonElement>(
            "/api/demo/inventario?componente=eritrocitos&estado=reservada");

        var conteo = inventario.GetProperty("conteo");
        Assert.Equal(0, conteo.GetProperty("disponibles").GetInt32());
        Assert.Equal(1, conteo.GetProperty("reservadas").GetInt32());
        Assert.Equal(0, conteo.GetProperty("bloqueadas").GetInt32());
        var unidad = Assert.Single(inventario.GetProperty("unidades").EnumerateArray());
        Assert.Equal("reservada", unidad.GetProperty("estado").GetString());
    }

    [Fact]
    public async Task Solicitud_ValidaModuloYDevuelveElCampoInvalido()
    {
        await using var app = CrearHost();
        await app.StartAsync();
        using var cliente = CrearCliente(app);
        var entrada = new NuevaSolicitud(Guid.Parse("20000000-0000-4000-8000-000000000001"), Guid.Parse("30000000-0000-4000-8000-000000000001"), "PLASMA", 0, "urgente");

        using var sinModulo = await cliente.PostAsJsonAsync("/api/demo/solicitudes", entrada);
        Assert.Equal(HttpStatusCode.Unauthorized, sinModulo.StatusCode);

        using var invalida = await EnviarSolicitud(cliente, "urgencias", entrada);
        Assert.Equal(HttpStatusCode.BadRequest, invalida.StatusCode);
        Assert.Equal("application/problem+json", invalida.Content.Headers.ContentType?.MediaType);
        var problema = await invalida.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(problema.GetProperty("errors").TryGetProperty("cantidad", out _));

        using var uidVacio = await EnviarSolicitud(cliente, "urgencias",
            entrada with { UidSolicitudOrigen = Guid.Empty, Cantidad = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, uidVacio.StatusCode);
        var errorUid = await uidVacio.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(errorUid.GetProperty("errors").TryGetProperty("uidSolicitudOrigen", out _));

        using var corregida = await EnviarSolicitud(cliente, "urgencias", entrada with { Cantidad = 1 });
        Assert.Equal(HttpStatusCode.Created, corregida.StatusCode);
    }

    [Fact]
    public async Task JsonIncompleto_Devuelve400SinDetallesInternos()
    {
        await using var app = CrearHost();
        await app.StartAsync();
        using var cliente = CrearCliente(app);
        using var contenido = new StringContent("{", Encoding.UTF8, "application/json");

        using var respuesta = await cliente.PostAsync("/api/demo/donadores", contenido);

        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Empty(await respuesta.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SolicitudUrgente_ReintentosCompartenFolioYElPedidoAdicionalTieneFolioPropio()
    {
        await using var app = CrearHost();
        await app.StartAsync();
        using var cliente = CrearCliente(app);
        var entrada = new NuevaSolicitud(Guid.Parse("20000000-0000-4000-8000-000000000001"), Guid.Parse("30000000-0000-4000-8000-000000000001"), "ERITROCITOS", 2, "urgente");

        var resultados = await Task.WhenAll(
            EnviarYLeerAcuse(cliente, "quirofano", entrada),
            EnviarYLeerAcuse(cliente, "quirofano", entrada),
            EnviarYLeerAcuse(cliente, "quirofano", entrada));

        var creacion = Assert.Single(resultados, resultado => resultado.Estado == HttpStatusCode.Created);
        Assert.Equal(2, resultados.Count(resultado => resultado.Estado == HttpStatusCode.OK));
        Assert.All(resultados, resultado => Assert.Equal(creacion.Folio, resultado.Folio));
        Assert.False(string.IsNullOrWhiteSpace(creacion.Folio));

        using var conflicto = await EnviarSolicitud(cliente, "quirofano", entrada with { Cantidad = 3 });
        Assert.Equal(HttpStatusCode.Conflict, conflicto.StatusCode);

        var consulta = creacion.Ubicacion;
        Assert.NotNull(consulta);
        Assert.Equal($"/api/demo/solicitudes/{creacion.Folio}", consulta.OriginalString);
        using var ajena = await ConsultarSolicitud(cliente, "urgencias", consulta);
        Assert.Equal(HttpStatusCode.NotFound, ajena.StatusCode);
        using var propia = await ConsultarSolicitud(cliente, "quirofano", consulta);
        Assert.Equal(HttpStatusCode.OK, propia.StatusCode);
        var estado = await propia.Content.ReadFromJsonAsync<EstadoSolicitud>();
        Assert.NotNull(estado);
        Assert.Equal(2, estado.PendientesDeEntrega);

        var adicional = await EnviarYLeerAcuse(cliente, "quirofano",
            entrada with { UidSolicitudOrigen = Guid.Parse("20000000-0000-4000-8000-000000000002"), Cantidad = 1 });
        Assert.Equal(HttpStatusCode.Created, adicional.Estado);
        Assert.NotEqual(creacion.Folio, adicional.Folio);
    }

    [Fact]
    public async Task LimiteDeDemo_NoAfectaLaConsultaDeEstado()
    {
        await using var app = CrearHost();
        await app.StartAsync();
        using var cliente = CrearCliente(app);

        for (var intento = 0; intento < 60; intento++)
        {
            using var consulta = await cliente.GetAsync("/api/demo/inventario");
            Assert.Equal(HttpStatusCode.OK, consulta.StatusCode);
        }

        using var excedida = await cliente.GetAsync("/api/demo/inventario");
        Assert.Equal(HttpStatusCode.TooManyRequests, excedida.StatusCode);
        using var salud = await cliente.GetAsync("/api/estado");
        Assert.Equal(HttpStatusCode.OK, salud.StatusCode);
    }

    [Fact]
    public async Task Produccion_SoloExponeElEndpointDeEstado()
    {
        await using var app = CrearHost(Environments.Production);
        await app.StartAsync();
        using var cliente = CrearCliente(app);

        using var salud = await cliente.GetAsync("/api/estado");
        Assert.Equal(HttpStatusCode.OK, salud.StatusCode);
        using var inventario = await cliente.GetAsync("/api/demo/inventario");
        Assert.Equal(HttpStatusCode.NotFound, inventario.StatusCode);
        using var registro = await cliente.PostAsJsonAsync("/api/demo/donadores",
            new { Referencia = "PRUEBA-HTTP", Nombre = "Donador de prueba" });
        Assert.Equal(HttpStatusCode.NotFound, registro.StatusCode);
    }

    private static WebApplication CrearHost(string entorno = "Development") =>
        AplicacionWeb.Crear(new WebApplicationOptions
        {
            EnvironmentName = entorno,
            Args = ["--urls", "http://127.0.0.1:0", "--Logging:LogLevel:Default", "Warning"]
        });

    private static HttpClient CrearCliente(WebApplication app) =>
        new() { BaseAddress = new Uri(app.Urls.Single()) };

    private static async Task<HttpResponseMessage> EnviarSolicitud(
        HttpClient cliente, string modulo, NuevaSolicitud entrada)
    {
        using var solicitud = new HttpRequestMessage(HttpMethod.Post, "/api/demo/solicitudes");
        solicitud.Headers.Add("X-Servicio-Simulado", modulo);
        solicitud.Content = JsonContent.Create(entrada);
        return await cliente.SendAsync(solicitud);
    }

    private static async Task<HttpResponseMessage> ConsultarSolicitud(
        HttpClient cliente, string modulo, Uri ubicacion)
    {
        using var consulta = new HttpRequestMessage(HttpMethod.Get, ubicacion);
        consulta.Headers.Add("X-Servicio-Simulado", modulo);
        return await cliente.SendAsync(consulta);
    }

    private static async Task<(HttpStatusCode Estado, string? Folio, Uri? Ubicacion)> EnviarYLeerAcuse(
        HttpClient cliente, string modulo, NuevaSolicitud entrada)
    {
        using var respuesta = await EnviarSolicitud(cliente, modulo, entrada);
        respuesta.EnsureSuccessStatusCode();
        var acuse = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
        return (respuesta.StatusCode, acuse.GetProperty("folio").GetString(), respuesta.Headers.Location);
    }
}
