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
        using var cliente = Crear(HttpStatusCode.OK, "{\"insumoId\":\"BOL-RECOL-450\",\"disponibles\":0,\"unidadMedida\":\"PZA\"}");
        var resultado = await new ConsultaInsumoHttp(cliente).ConsultarAsync("BOL-RECOL-450", CancellationToken.None);
        Assert.Equal(EstadoConsultaInsumo.Confirmada, resultado.Estado);
        Assert.Equal(0, resultado.Disponibles);
        Assert.Equal("PZA", resultado.UnidadMedida);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, EstadoConsultaInsumo.NoEncontrada)]
    [InlineData(HttpStatusCode.Forbidden, EstadoConsultaInsumo.SinAcceso)]
    [InlineData(HttpStatusCode.ServiceUnavailable, EstadoConsultaInsumo.Indisponible)]
    public async Task ErroresNoSeInterpretanComoExistenciaCero(HttpStatusCode codigo, EstadoConsultaInsumo estado)
    {
        using var cliente = Crear(codigo, "{}");
        var resultado = await new ConsultaInsumoHttp(cliente).ConsultarAsync("BOL-RECOL-450", CancellationToken.None);
        Assert.Equal(estado, resultado.Estado);
        Assert.Null(resultado.Disponibles);
    }

    [Theory]
    [InlineData("{\"insumoId\":\"OTRO\",\"disponibles\":3}")]
    [InlineData("{\"insumoId\":\"BOL-RECOL-450\",\"disponibles\":-1}")]
    [InlineData("{\"insumoId\":\"BOL-RECOL-450\",\"disponibles\":\"cero\"}")]
    public async Task AcuseInvalidoNoSeDaPorConfirmado(string json)
    {
        using var cliente = Crear(HttpStatusCode.OK, json);
        var resultado = await new ConsultaInsumoHttp(cliente).ConsultarAsync("BOL-RECOL-450", CancellationToken.None);
        Assert.Equal(EstadoConsultaInsumo.Indisponible, resultado.Estado);
        Assert.Null(resultado.Disponibles);
    }

    private static HttpClient Crear(HttpStatusCode codigo, string json) => new(new Respuesta(codigo, json))
        { BaseAddress = new Uri("https://almacen.example") };
    private sealed class Respuesta(HttpStatusCode codigo, string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(codigo) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    }
}
