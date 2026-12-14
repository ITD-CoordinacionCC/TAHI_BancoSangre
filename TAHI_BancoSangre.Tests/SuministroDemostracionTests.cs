using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Solicitudes;
using TAHI_BancoSangre.Aplicacion.Suministro;
using TAHI_BancoSangre.Dominio.Inventario;
using TAHI_BancoSangre.Infraestructura.Demostracion;

namespace TAHI_BancoSangre.Tests;

public sealed partial class ApiDemostracionTests
{
    private const string ApiDemo = "/api/demo";
    private const string SuministroDemo = ApiDemo + "/suministro";
    private const string Operador = "banco-sangre";
    private const string Quirofano = "quirofano";

    [Fact]
    public async Task Adicional_BloqueoReemplazoYEntregaConservanElSaldoYElAcuse()
    {
        await using var app = CrearHost();
        await app.StartAsync();
        using var cliente = CrearCliente(app);

        var original = await CrearPedidoSuministro(cliente);
        var entradaAdicional = new NuevaSolicitudAdicional(Guid.NewGuid(), "PLAQUETAS", 1, "URGENTE");
        var rutaAdicional = $"{ApiDemo}/solicitudes/{original}/adicionales";
        using var adicional = await Llamar(cliente, HttpMethod.Post, rutaAdicional, Quirofano, entradaAdicional);
        Assert.Equal(HttpStatusCode.Created, adicional.StatusCode);
        var acuse = await adicional.Content.ReadFromJsonAsync<JsonElement>();
        var folio = acuse.GetProperty("folio").GetString()!;
        Assert.Equal(original, acuse.GetProperty("folioOriginal").GetString());
        Assert.NotEqual(original, folio);
        using var repetido = await Llamar(cliente, HttpMethod.Post, rutaAdicional, Quirofano, entradaAdicional);
        Assert.Equal(HttpStatusCode.OK, repetido.StatusCode);
        Assert.Equal(folio, (await repetido.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("folio").GetString());
        using var conflicto = await Llamar(cliente, HttpMethod.Post, rutaAdicional, Quirofano, entradaAdicional with { Cantidad = 2 });
        Assert.Equal(HttpStatusCode.Conflict, conflicto.StatusCode);
        using var otroModulo = await Llamar(cliente, HttpMethod.Post, rutaAdicional, "urgencias", entradaAdicional);
        Assert.Equal(HttpStatusCode.NotFound, otroModulo.StatusCode);

        var candidata = await IngresarUnidad(cliente, "O");
        var reemplazo = await IngresarUnidad(cliente, "O");
        var otroGrupo = await IngresarUnidad(cliente, "A");
        Assert.Equal(0, await Disponibles(cliente));
        await Liberar(cliente, candidata);
        await Liberar(cliente, reemplazo);
        await Liberar(cliente, otroGrupo);
        Assert.Equal(2, await Disponibles(cliente));

        await Cruce(cliente, folio, candidata);
        using var reserva = await Reservar(cliente, folio, candidata);
        Assert.Equal(HttpStatusCode.OK, reserva.StatusCode);
        await ValidarSaldo(cliente, folio, 1, 0, 1);
        Assert.Equal(1, await Disponibles(cliente));

        using var bloqueo = await Llamar(cliente, HttpMethod.Post, $"{SuministroDemo}/unidades/{candidata}/bloqueo",
            Operador, new { Motivo = "Incidencia ficticia de refrigeración" });
        bloqueo.EnsureSuccessStatusCode();
        Assert.Equal(folio, (await bloqueo.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("folioAfectado").GetString());
        await ValidarSaldo(cliente, folio, 0, 0, 1);
        Assert.Equal(1, await Disponibles(cliente));
        var uidOperacion = Guid.NewGuid();
        var rutaEntrega = $"{SuministroDemo}/solicitudes/{folio}/entregas";
        using var bloqueada = await Llamar(cliente, HttpMethod.Post, rutaEntrega, Operador,
            new { UidOperacionOrigen = uidOperacion, Unidades = new[] { candidata } });
        Assert.Equal(HttpStatusCode.Conflict, bloqueada.StatusCode);

        await Cruce(cliente, folio, reemplazo);
        using var reservaReemplazo = await Reservar(cliente, folio, reemplazo);
        reservaReemplazo.EnsureSuccessStatusCode();
        var despacho = new { UidOperacionOrigen = uidOperacion, Unidades = new[] { reemplazo } };
        using var entrega = await Llamar(cliente, HttpMethod.Post, rutaEntrega, Operador, despacho);
        Assert.Equal(HttpStatusCode.Created, entrega.StatusCode);
        var detalle = await entrega.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(folio, detalle.GetProperty("folioSolicitud").GetString());
        Assert.Equal(reemplazo, Assert.Single(detalle.GetProperty("unidades").EnumerateArray()).GetGuid());
        using var reintento = await Llamar(cliente, HttpMethod.Post, rutaEntrega, Operador, despacho);
        Assert.Equal(HttpStatusCode.OK, reintento.StatusCode);
        var detalleRepetido = await reintento.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(detalle.GetProperty("folioEntrega").GetString(), detalleRepetido.GetProperty("folioEntrega").GetString());
        using var distinto = await Llamar(cliente, HttpMethod.Post, rutaEntrega, Operador,
            new { UidOperacionOrigen = uidOperacion, Unidades = new[] { candidata } });
        Assert.Equal(HttpStatusCode.Conflict, distinto.StatusCode);

        using var consulta = await Llamar(cliente, HttpMethod.Get, entrega.Headers.Location!.OriginalString, Quirofano);
        Assert.Equal(HttpStatusCode.OK, consulta.StatusCode);
        using var consultaAjena = await Llamar(cliente, HttpMethod.Get, entrega.Headers.Location.OriginalString, "urgencias");
        Assert.Equal(HttpStatusCode.NotFound, consultaAjena.StatusCode);
        await ValidarSaldo(cliente, folio, 0, 1, 0);
        await ValidarSaldo(cliente, original, 0, 0, 1);
        using var estadoAdicional = await Llamar(cliente, HttpMethod.Get, $"{ApiDemo}/solicitudes/{folio}", Quirofano);
        var estado = (await estadoAdicional.Content.ReadFromJsonAsync<EstadoSolicitud>())!;
        var entregaAsociada = Assert.Single(estado.Entregas!);
        Assert.Equal(detalle.GetProperty("folioEntrega").GetString(), entregaAsociada.FolioEntrega);
        Assert.Equal(reemplazo, Assert.Single(entregaAsociada.Unidades));
        using var estadoOriginal = await Llamar(cliente, HttpMethod.Get, $"{ApiDemo}/solicitudes/{original}", Quirofano);
        Assert.Empty((await estadoOriginal.Content.ReadFromJsonAsync<EstadoSolicitud>())!.Entregas!);
        Assert.Equal(0, await Disponibles(cliente));
    }

    [Fact]
    public async Task ReservasSimultaneas_SoloUnFolioObtieneLaMismaUnidad()
    {
        await using var app = CrearHost();
        await app.StartAsync();
        using var cliente = CrearCliente(app);
        var primero = await CrearPedidoSuministro(cliente);
        var segundo = await CrearPedidoSuministro(cliente);
        var unidad = await IngresarUnidad(cliente, "O");
        await Liberar(cliente, unidad);
        await Cruce(cliente, primero, unidad);
        await Cruce(cliente, segundo, unidad);

        var respuestas = await Task.WhenAll(Reservar(cliente, primero, unidad), Reservar(cliente, segundo, unidad));
        using var respuestaPrimera = respuestas[0];
        using var respuestaSegunda = respuestas[1];
        Assert.Single(respuestas, respuesta => respuesta.StatusCode == HttpStatusCode.OK);
        Assert.Single(respuestas, respuesta => respuesta.StatusCode == HttpStatusCode.Conflict);
        await ValidarSaldo(cliente, primero, respuestaPrimera.IsSuccessStatusCode ? 1 : 0, 0, 1);
        await ValidarSaldo(cliente, segundo, respuestaSegunda.IsSuccessStatusCode ? 1 : 0, 0, 1);
        Assert.Equal(0, await Disponibles(cliente));
    }

    [Fact]
    public async Task Reserva_RechazaCruceIncompatibleYRespetaElSaldo()
    {
        await using var app = CrearHost();
        await app.StartAsync();
        using var cliente = CrearCliente(app);
        var folio = await CrearPedidoSuministro(cliente);
        var unidad = await IngresarUnidad(cliente, "O");
        await Liberar(cliente, unidad);
        await Cruce(cliente, folio, unidad, compatible: false);
        using var incompatible = await Reservar(cliente, folio, unidad);
        Assert.Equal(HttpStatusCode.Conflict, incompatible.StatusCode);
        await ValidarSaldo(cliente, folio, 0, 0, 1);

        await Cruce(cliente, folio, unidad);
        using var intentaServicio = await Llamar(cliente, HttpMethod.Post,
            $"{SuministroDemo}/solicitudes/{folio}/reservas/{unidad}", Quirofano);
        Assert.Equal(HttpStatusCode.Forbidden, intentaServicio.StatusCode);

        using var reserva = await Reservar(cliente, folio, unidad);
        reserva.EnsureSuccessStatusCode();
        var extra = await IngresarUnidad(cliente, "O");
        await Liberar(cliente, extra);
        await Cruce(cliente, folio, extra);
        using var excedida = await Reservar(cliente, folio, extra);
        Assert.Equal(HttpStatusCode.Conflict, excedida.StatusCode);
        using var cierre = await Llamar(cliente, HttpMethod.Delete, $"{SuministroDemo}/solicitudes/{folio}/reservas/{unidad}", Operador);
        cierre.EnsureSuccessStatusCode();
        await ValidarSaldo(cliente, folio, 0, 0, 1);
        Assert.Equal(2, await Disponibles(cliente));
    }

    [Fact]
    public void EntregaConUnidadVencida_RechazaLaOperacionCompleta()
    {
        var reloj = new RelojDemo(new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero));
        var repositorio = new BancoSangreEnMemoria(reloj);
        var solicitud = repositorio.Registrar(Quirofano,
            new DatosSolicitud(Guid.NewGuid(), Guid.NewGuid(), "PLAQUETAS", 2, "NORMAL", null)).Dato;
        var vigente = Guid.NewGuid();
        var vencePrimero = Guid.NewGuid();
        var operador = "Operador ficticio";
        var resultado = new ResultadoCruce(Guid.NewGuid(), true, operador);
        repositorio.RegistrarIngreso(new(vigente, "PLAQUETAS", EstadoUnidad.PendienteLiberacion, "DEMO", reloj.Ahora.AddDays(2)));
        repositorio.RegistrarIngreso(new(vencePrimero, "PLAQUETAS", EstadoUnidad.PendienteLiberacion, "DEMO", reloj.Ahora.AddDays(1)));
        foreach (var uid in new[] { vigente, vencePrimero })
        {
            repositorio.Liberar(uid, operador);
            repositorio.RegistrarCruce(solicitud.Folio, uid, resultado);
            repositorio.Reservar(solicitud.Folio, uid);
        }

        reloj.Ahora = reloj.Ahora.AddDays(1);
        var operacion = Guid.NewGuid();
        Assert.Throws<ConflictoSuministro>(() => repositorio.Entregar(solicitud.Folio, operacion, [vigente, vencePrimero]));
        var saldo = repositorio.Consultar(Quirofano, solicitud.Folio);
        Assert.NotNull(saldo);
        Assert.Equal(2, saldo.Reservadas);
        Assert.Equal(0, saldo.Entregadas);
        Assert.Equal(2, saldo.PendientesDeEntrega);
        Assert.Equal(EstadoRegistro.Creado, repositorio.Entregar(solicitud.Folio, operacion, [vigente]).Estado);
    }

    private sealed class RelojDemo(DateTimeOffset ahora) : TimeProvider
    {
        public DateTimeOffset Ahora { get; set; } = ahora;

        public override DateTimeOffset GetUtcNow() => Ahora;
    }

    private static async Task<string> CrearPedidoSuministro(HttpClient cliente)
    {
        var entrada = new NuevaSolicitud(Guid.NewGuid(), Guid.NewGuid(), "PLAQUETAS", 1, "NORMAL");
        var acuse = await EnviarYLeerAcuse(cliente, Quirofano, entrada);
        Assert.Equal(HttpStatusCode.Created, acuse.Estado);
        return acuse.Folio!;
    }

    private static async Task<Guid> IngresarUnidad(HttpClient cliente, string grupo)
    {
        var uid = Guid.NewGuid();
        using var respuesta = await Llamar(cliente, HttpMethod.Post, $"{ApiDemo}/inventario/ingresos", Operador,
            new { Uid = uid, Componente = "PLAQUETAS", Ubicacion = "DEMO", Caducidad = DateTimeOffset.UtcNow.AddDays(1), Grupo = grupo, Rh = "POSITIVO" });
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        return uid;
    }

    private static async Task Liberar(HttpClient cliente, Guid unidad)
    {
        using var respuesta = await Llamar(cliente, HttpMethod.Post, $"{SuministroDemo}/unidades/{unidad}/liberacion",
            Operador, new { Responsable = "Operador ficticio" });
        respuesta.EnsureSuccessStatusCode();
    }

    private static async Task Cruce(HttpClient cliente, string folio, Guid unidad, bool compatible = true)
    {
        using var respuesta = await Llamar(cliente, HttpMethod.Post, $"{SuministroDemo}/solicitudes/{folio}/unidades/{unidad}/cruce",
            Operador, new { UidMuestra = Guid.NewGuid(), Compatible = compatible, Responsable = "Operador ficticio" });
        respuesta.EnsureSuccessStatusCode();
    }

    private static Task<HttpResponseMessage> Reservar(HttpClient cliente, string folio, Guid unidad) =>
        Llamar(cliente, HttpMethod.Post, $"{SuministroDemo}/solicitudes/{folio}/reservas/{unidad}", Operador);

    private static async Task ValidarSaldo(HttpClient cliente, string folio, int reservadas, int entregadas, int pendientes)
    {
        using var respuesta = await Llamar(cliente, HttpMethod.Get, $"{ApiDemo}/solicitudes/{folio}", Quirofano);
        respuesta.EnsureSuccessStatusCode();
        var estado = await respuesta.Content.ReadFromJsonAsync<EstadoSolicitud>();
        Assert.NotNull(estado);
        Assert.Equal(reservadas, estado.Reservadas);
        Assert.Equal(entregadas, estado.Entregadas);
        Assert.Equal(pendientes, estado.PendientesDeEntrega);
    }

    private static async Task<int> Disponibles(HttpClient cliente)
    {
        using var respuesta = await Llamar(cliente, HttpMethod.Get,
            $"{ApiDemo}/disponibilidad?componente=PLAQUETAS&grupo=O&rh=POSITIVO", Quirofano);
        respuesta.EnsureSuccessStatusCode();
        return (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("disponibles").GetInt32();
    }

    private static async Task<HttpResponseMessage> Llamar(HttpClient cliente, HttpMethod metodo, string ruta, string actor,
        object? datos = null)
    {
        using var peticion = new HttpRequestMessage(metodo, ruta);
        peticion.Headers.Add("X-Servicio-Simulado", actor);
        if (datos is not null)
        {
            peticion.Content = JsonContent.Create(datos);
        }

        return await cliente.SendAsync(peticion);
    }
}
