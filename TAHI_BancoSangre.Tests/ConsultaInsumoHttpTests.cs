using System.Net;
using System.Text;
using TAHI_BancoSangre.Aplicacion.Almacen;
using TAHI_BancoSangre.Infraestructura.Almacen;

namespace TAHI_BancoSangre.Tests;

public sealed class ConsultaInsumoHttpTests
{
    [Fact]
    public async Task CeroConfirmadoNoEsUnErrorDeConsulta()
    {
        using var cliente = Crear(HttpStatusCode.OK, "[{\"clave\":\"BOL-RECOL-450\",\"libre\":0}]");
        var resultado = await Consulta(cliente).ConsultarAsync("BOL-RECOL-450", CancellationToken.None);
        Assert.Equal(EstadoConsultaInsumo.Confirmada, resultado.Estado);
        Assert.Equal(0, resultado.Disponibles);
        Assert.Null(resultado.UnidadMedida);
    }

    [Fact]
    public async Task SumaExistenciasLibresDeLasFilasDelMismoInsumo()
    {
        using var cliente = Crear(HttpStatusCode.OK, "[{\"clave\":\"BOL-RECOL-450\",\"libre\":2.5},{\"clave\":\"BOL-RECOL-450\",\"libre\":3}]");
        var resultado = await Consulta(cliente).ConsultarAsync("BOL-RECOL-450", CancellationToken.None);
        Assert.Equal(EstadoConsultaInsumo.Confirmada, resultado.Estado);
        Assert.Equal(5.5m, resultado.Disponibles);
    }

    [Fact]
    public async Task UnaListaVaciaNoConfirmaExistenciaCero()
    {
        using var cliente = Crear(HttpStatusCode.OK, "[]");
        var resultado = await Consulta(cliente).ConsultarAsync("BOL-RECOL-450", CancellationToken.None);
        Assert.Equal(EstadoConsultaInsumo.SinCoincidencias, resultado.Estado);
        Assert.Null(resultado.Disponibles);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, EstadoConsultaInsumo.NoEncontrada)]
    [InlineData(HttpStatusCode.Forbidden, EstadoConsultaInsumo.SinAcceso)]
    [InlineData(HttpStatusCode.ServiceUnavailable, EstadoConsultaInsumo.Indisponible)]
    public async Task ErroresNoSeInterpretanComoExistenciaCero(HttpStatusCode codigo, EstadoConsultaInsumo estado)
    {
        using var cliente = Crear(codigo, "{}");
        var resultado = await Consulta(cliente).ConsultarAsync("BOL-RECOL-450", CancellationToken.None);
        Assert.Equal(estado, resultado.Estado);
        Assert.Null(resultado.Disponibles);
    }

    [Theory]
    [InlineData("[{\"clave\":\"OTRO\",\"libre\":3}]")]
    [InlineData("[{\"clave\":\"BOL-RECOL-450\",\"libre\":-1}]")]
    [InlineData("[{\"clave\":\"BOL-RECOL-450\",\"libre\":\"cero\"}]")]
    [InlineData("{\"clave\":\"BOL-RECOL-450\",\"libre\":0}")]
    public async Task AcuseInvalidoNoSeDaPorConfirmado(string json)
    {
        using var cliente = Crear(HttpStatusCode.OK, json);
        var resultado = await Consulta(cliente).ConsultarAsync("BOL-RECOL-450", CancellationToken.None);
        Assert.Equal(EstadoConsultaInsumo.Indisponible, resultado.Estado);
        Assert.Null(resultado.Disponibles);
    }

    private static HttpClient Crear(HttpStatusCode codigo, string json) => new(new Respuesta(codigo, json))
        { BaseAddress = new Uri("https://almacen.example") };
    private static ConsultaInsumoHttp Consulta(HttpClient cliente) => new(cliente, "UNIDAD-PRUEBA", "CENTRAL");
    private sealed class Respuesta(HttpStatusCode codigo, string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal("/api/inventario?unidad=UNIDAD-PRUEBA&almacen=CENTRAL&clave=BOL-RECOL-450", request.RequestUri!.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(codigo) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }
}
