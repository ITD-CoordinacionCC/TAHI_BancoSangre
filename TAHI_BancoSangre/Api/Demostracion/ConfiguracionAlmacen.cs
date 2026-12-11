using System.Net.Http.Headers;
using TAHI_BancoSangre.Aplicacion.Almacen;
using TAHI_BancoSangre.Infraestructura.Almacen;

namespace TAHI_BancoSangre.Api.Demostracion;

internal static class ConfiguracionAlmacen
{
    internal static void Registrar(WebApplicationBuilder builder)
    {
        var configuracion = builder.Configuration.GetSection("Almacen");
        if (!Uri.TryCreate(configuracion["Url"], UriKind.Absolute, out var destino) ||
            destino.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(destino.UserInfo) ||
            destino.AbsolutePath != "/" || !string.IsNullOrEmpty(destino.Query) || !string.IsNullOrEmpty(destino.Fragment))
            throw new InvalidOperationException("Configura Almacen:Url con el origen HTTPS de Almacén.");

        var unidad = Leer("Unidad", 128);
        var almacen = Leer("Nombre", 128);
        if (!Guid.TryParse(configuracion["AreaSolicitanteUid"], out var area) || area == Guid.Empty)
            throw new InvalidOperationException("Configura Almacen:AreaSolicitanteUid con el área autorizada.");
        var token = Leer("Token", 8192);
        if (token.Any(char.IsWhiteSpace))
            throw new InvalidOperationException("Configura un token de servicio válido para Almacén.");

        builder.Services.AddHttpClient("Almacen", cliente =>
        {
            cliente.BaseAddress = destino;
            cliente.Timeout = TimeSpan.FromSeconds(10);
            cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });

        builder.Services.AddScoped<IConsultaInsumoAlmacen>(servicios =>
            new ConsultaInsumoHttp(servicios.GetRequiredService<IHttpClientFactory>().CreateClient("Almacen"), unidad, almacen));
        builder.Services.AddScoped<IEnvioRequisicionAlmacen>(servicios =>
            new EnvioRequisicionHttp(servicios.GetRequiredService<IHttpClientFactory>().CreateClient("Almacen"), area));

        string Leer(string clave, int limite) => configuracion[clave]?.Trim() is { Length: > 0 } valor && valor.Length <= limite
            ? valor
            : throw new InvalidOperationException($"Configura Almacen:{clave}.");
    }
}
