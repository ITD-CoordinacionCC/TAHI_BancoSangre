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

public sealed partial class ApiDemostracionTests
{
    [Fact]
    public async Task PrimerRecorrido_DonadorUnidadYSolicitudSePuedenConsultar()
    {
        await using var app = CrearHost();
        await app.StartAsync();
        using var cliente = CrearCliente(app);
        using var donador = await cliente.PostAsJsonAsync("/api/demo/donadores", new { Referencia = "RECORRIDO-01", Nombre = "Persona ficticia" });
        Assert.Equal(HttpStatusCode.Created, donador.StatusCode);
        using var historial = await cliente.GetAsync(donador.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, historial.StatusCode);

        var uidUnidad = Guid.NewGuid();
        using var ingreso = await cliente.PostAsJsonAsync("/api/demo/inventario/ingresos", new { Uid = uidUnidad, Componente = "PLASMA_FRESCO_CONGELADO", Ubicacion = "A1", Caducidad = "2027-12-31T12:00:00Z" });
        Assert.Equal(HttpStatusCode.Created, ingreso.StatusCode);
        var inventario = await cliente.GetFromJsonAsync<JsonElement>("/api/demo/inventario?estado=pendienteLiberacion");
        Assert.Contains(inventario.GetProperty("unidades").EnumerateArray(), unidad => unidad.GetProperty("uid").GetGuid() == uidUnidad);

        var entrada = new NuevaSolicitud(Guid.NewGuid(), Guid.NewGuid(), "PLASMA_FRESCO_CONGELADO", 2, "urgente");
        var acuse = await EnviarYLeerAcuse(cliente, "quirofano", entrada);
        Assert.Equal(HttpStatusCode.Created, acuse.Estado);
        Assert.NotNull(acuse.Ubicacion);
        using var consulta = await ConsultarSolicitud(cliente, "quirofano", acuse.Ubicacion);
        Assert.Equal(HttpStatusCode.OK, consulta.StatusCode);
        var estado = await consulta.Content.ReadFromJsonAsync<EstadoSolicitud>();
        Assert.NotNull(estado);
        Assert.Equal(2, estado.PendientesDeEntrega);
        Assert.Equal(0, estado.Reservadas);
    }

    [Fact]
    public async Task Ingreso_SeConsultaSinContarseDisponible_YRechazaUidDuplicado()
    {
        await using var app = CrearHost();
        await app.StartAsync();
        using var cliente = CrearCliente(app);
        var entrada = new { Uid = Guid.NewGuid(), Componente = "plasma_fresco_congelado", Ubicacion = "A1", Caducidad = "2027-12-31T12:00:00Z" };

        using var registro = await cliente.PostAsJsonAsync("/api/demo/inventario/ingresos", entrada);
        Assert.Equal(HttpStatusCode.Created, registro.StatusCode);
        using var repetido = await cliente.PostAsJsonAsync("/api/demo/inventario/ingresos", entrada);
        Assert.Equal(HttpStatusCode.Conflict, repetido.StatusCode);
        var inventario = await cliente.GetFromJsonAsync<JsonElement>("/api/demo/inventario?componente=plasma_fresco_congelado&estado=pendienteLiberacion");
        var unidad = Assert.Single(inventario.GetProperty("unidades").EnumerateArray());
        Assert.Equal(entrada.Uid, unidad.GetProperty("uid").GetGuid());
        Assert.Equal("A1", unidad.GetProperty("ubicacion").GetString());
        Assert.Equal(0, inventario.GetProperty("conteo").GetProperty("disponibles").GetInt32());
        using var invalida = await cliente.PostAsJsonAsync("/api/demo/inventario/ingresos", new { Uid = Guid.NewGuid(), Componente = "PLASMA_FRESCO_CONGELADO", Ubicacion = "A1" });
        Assert.Equal(HttpStatusCode.BadRequest, invalida.StatusCode);
    }

    [Fact]
    public async Task IngresosSimultaneos_ConElMismoUidRegistranUnaSolaUnidad()
    {
        await using var app = CrearHost();
        await app.StartAsync();
        using var cliente = CrearCliente(app);
        var entrada = new { Uid = Guid.NewGuid(), Componente = "PLASMA_FRESCO_CONGELADO", Ubicacion = "A1", Caducidad = "2027-12-31T12:00:00Z" };

        var respuestas = await Task.WhenAll(
            cliente.PostAsJsonAsync("/api/demo/inventario/ingresos", entrada),
            cliente.PostAsJsonAsync("/api/demo/inventario/ingresos", entrada));
        try
        {
            Assert.Single(respuestas, respuesta => respuesta.StatusCode == HttpStatusCode.Created);
            Assert.Single(respuestas, respuesta => respuesta.StatusCode == HttpStatusCode.Conflict);
            var inventario = await cliente.GetFromJsonAsync<JsonElement>("/api/demo/inventario?estado=pendienteLiberacion");
            Assert.Single(inventario.GetProperty("unidades").EnumerateArray());
        }
        finally
        {
            foreach (var respuesta in respuestas) respuesta.Dispose();
        }
    }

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
    public async Task Donador_ReenviosSimultaneosConservanElUidYRechazanDatosDistintos()
    {
        await using var app = CrearHost();
        await app.StartAsync();
        using var cliente = CrearCliente(app);
        var entrada = new { Referencia = "CONCURRENTE-01", Nombre = "Nombre ficticio" };
        var respuestas = await Task.WhenAll(
            cliente.PostAsJsonAsync("/api/demo/donadores", entrada),
            cliente.PostAsJsonAsync("/api/demo/donadores", entrada));
        try
        {
            Assert.Single(respuestas, r => r.StatusCode == HttpStatusCode.Created);
            Assert.Single(respuestas, r => r.StatusCode == HttpStatusCode.OK);
            var datos = await Task.WhenAll(respuestas.Select(r => r.Content.ReadFromJsonAsync<Donador>()));
            Assert.All(datos, d => Assert.NotNull(d));
            Assert.Equal(datos[0]!.Uid, datos[1]!.Uid);
            using var conflicto = await cliente.PostAsJsonAsync("/api/demo/donadores",
                new { entrada.Referencia, Nombre = "Otro nombre" });
            Assert.Equal(HttpStatusCode.Conflict, conflicto.StatusCode);
        }
        finally
        {
            foreach (var respuesta in respuestas) respuesta.Dispose();
        }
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
        var entrada = new NuevaSolicitud(Guid.Parse("20000000-0000-4000-8000-000000000001"), Guid.Parse("30000000-0000-4000-8000-000000000001"), "PLASMA_FRESCO_CONGELADO", 0, "urgente");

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
    public async Task Catalogo_RechazaComponentesDesconocidosYDistingueUnComponenteSinExistencias()
    {
        await using var app = CrearHost();
        await app.StartAsync();
        using var cliente = CrearCliente(app);
        const string desconocido = "NO_CATALOGADO";
        var entrada = new NuevaSolicitud(Guid.NewGuid(), Guid.NewGuid(), desconocido, 1, "NORMAL");
        using var inicial = await EnviarSolicitud(cliente, "quirofano", entrada);
        Assert.Equal(HttpStatusCode.BadRequest, inicial.StatusCode);
        Assert.True((await inicial.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("componente", out _));

        var origen = await EnviarYLeerAcuse(cliente, "quirofano", entrada with { Componente = "crioprecipitado" });
        Assert.Equal(HttpStatusCode.Created, origen.Estado);
        var adicional = new NuevaSolicitudAdicional(Guid.NewGuid(), desconocido, 1, "NORMAL");
        using var respuestaAdicional = await Llamar(cliente, HttpMethod.Post,
            $"/api/demo/solicitudes/{origen.Folio}/adicionales", "quirofano", adicional);
        Assert.Equal(HttpStatusCode.BadRequest, respuestaAdicional.StatusCode);

        using var consultaInvalida = await Llamar(cliente, HttpMethod.Get,
            $"/api/demo/disponibilidad?componente={desconocido}", "quirofano");
        Assert.Equal(HttpStatusCode.BadRequest, consultaInvalida.StatusCode);
        using var sinExistencias = await Llamar(cliente, HttpMethod.Get,
            "/api/demo/disponibilidad?componente=crioprecipitado", "quirofano");
        Assert.Equal(HttpStatusCode.OK, sinExistencias.StatusCode);
        Assert.Equal(0, (await sinExistencias.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("disponibles").GetInt32());
    }

    [Fact]
    public async Task Solicitud_ReintentosCompartenFolioYOtraSolicitudTieneFolioPropio()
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

        var otraSolicitud = await EnviarYLeerAcuse(cliente, "quirofano",
            entrada with { UidSolicitudOrigen = Guid.Parse("20000000-0000-4000-8000-000000000002"), Cantidad = 1 });
        Assert.Equal(HttpStatusCode.Created, otraSolicitud.Estado);
        Assert.NotEqual(creacion.Folio, otraSolicitud.Folio);
    }

    [Theory]
    [InlineData("urgencias")]
    [InlineData("quirofano")]
    [InlineData("piso-hospitalario")]
    public async Task Solicitud_CadaServicioPuedeRegistrarYConsultarSuFolio(string modulo)
    {
        await using var app = CrearHost();
        await app.StartAsync();
        using var cliente = CrearCliente(app);
        var entrada = new NuevaSolicitud(Guid.NewGuid(), Guid.NewGuid(), "PLASMA_FRESCO_CONGELADO", 2, "urgente");
        var acuse = await EnviarYLeerAcuse(cliente, modulo, entrada);
        Assert.Equal(HttpStatusCode.Created, acuse.Estado);
        Assert.NotNull(acuse.Ubicacion);
        using var respuesta = await ConsultarSolicitud(cliente, modulo, acuse.Ubicacion);
        var solicitud = await respuesta.Content.ReadFromJsonAsync<EstadoSolicitud>();
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.NotNull(solicitud);
        Assert.Equal(acuse.Folio, solicitud.Folio);
        Assert.Equal(2, solicitud.Solicitadas);
        Assert.Equal(2, solicitud.PendientesDeEntrega);
    }

    [Fact]
    public async Task Ingreso_DatosInvalidosNoModificanElInventario()
    {
        await using var app = CrearHost();
        await app.StartAsync();
        using var cliente = CrearCliente(app);
        var uid = Guid.NewGuid();
        using var sinUbicacion = await cliente.PostAsJsonAsync("/api/demo/inventario/ingresos",
            new { Uid = uid, Componente = "PLASMA_FRESCO_CONGELADO", Ubicacion = " ", Caducidad = "2027-12-31T12:00:00Z" });
        Assert.Equal(HttpStatusCode.BadRequest, sinUbicacion.StatusCode);
        var error = await sinUbicacion.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(error.GetProperty("errors").TryGetProperty("ubicacion", out _));
        using var uidVacio = await cliente.PostAsJsonAsync("/api/demo/inventario/ingresos",
            new { Uid = Guid.Empty, Componente = "PLASMA_FRESCO_CONGELADO", Ubicacion = "A1", Caducidad = "2027-12-31T12:00:00Z" });
        Assert.Equal(HttpStatusCode.BadRequest, uidVacio.StatusCode);
        var inventario = await cliente.GetFromJsonAsync<JsonElement>("/api/demo/inventario?estado=pendienteLiberacion");
        Assert.Empty(inventario.GetProperty("unidades").EnumerateArray());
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
