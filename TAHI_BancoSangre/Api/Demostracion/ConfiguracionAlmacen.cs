using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using TAHI_BancoSangre.Api.Integracion;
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
        var http = builder.Services.AddHttpClient("Almacen", cliente =>
        {
            cliente.BaseAddress = destino;
            cliente.Timeout = TimeSpan.FromSeconds(10);
        }).ConfigurePrimaryHttpMessageHandler(() =>
        {
            var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
            var autoridad = configuracion["CertificadoAutoridadLaboratorio"];
            if (!string.IsNullOrWhiteSpace(autoridad))
            {
                if (!builder.Environment.IsDevelopment() || !destino.IsLoopback)
                    throw new InvalidOperationException("La autoridad de laboratorio requiere Development y Almacén en loopback.");
                var raiz = X509Certificate2.CreateFromPem(File.ReadAllText(autoridad));
                handler.ServerCertificateCustomValidationCallback = (_, certificado, _, errores) =>
                {
                    if (certificado is null || (errores & (SslPolicyErrors.RemoteCertificateNameMismatch |
                        SslPolicyErrors.RemoteCertificateNotAvailable)) != 0) return false;
                    using var cadena = new X509Chain();
                    cadena.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                    cadena.ChainPolicy.CustomTrustStore.Add(raiz);
                    cadena.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                    return cadena.Build(certificado);
                };
            }
            return handler;
        });

        switch (configuracion["Autenticacion"] ?? "TokenFijo")
        {
            case "Seg":
                var perfil = new PerfilSeg(builder.Configuration.GetSection("Seguridad"), builder.Environment.IsDevelopment());
                var endpoint = new Uri(perfil.Url.AbsoluteUri.TrimEnd('/') + "/connect/token");
                builder.Services.AddSingleton(new ClienteServicioSeg(endpoint, Leer("ClientId", 60), Leer("ClientSecret", 8192, recortar: false)));
                builder.Services.AddSingleton<TokensServicioSeg>();
                builder.Services.AddHttpClient(TokensServicioSeg.ClienteHttp, cliente =>
                {
                    cliente.Timeout = TimeSpan.FromSeconds(10);
                    cliente.MaxResponseContentBufferSize = 16384;
                }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
                http.AddHttpMessageHandler(sp => new AutorizacionAlmacenSeg(sp.GetRequiredService<TokensServicioSeg>(), destino));
                break;
            case "TokenFijo" when builder.Environment.IsDevelopment():
                var token = Leer("Token", 8192);
                if (token.Any(char.IsWhiteSpace))
                    throw new InvalidOperationException("Configura un token de servicio válido para Almacén.");
                http.ConfigureHttpClient(cliente =>
                    cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token));
                break;
            default:
                throw new InvalidOperationException("Configura Almacen:Autenticacion como Seg. TokenFijo se admite solo en Development.");
        }

        builder.Services.AddScoped<IConsultaInsumoAlmacen>(servicios =>
            new ConsultaInsumoHttp(servicios.GetRequiredService<IHttpClientFactory>().CreateClient("Almacen"), unidad, almacen));
        builder.Services.AddScoped<IEnvioRequisicionAlmacen>(servicios =>
            new EnvioRequisicionHttp(servicios.GetRequiredService<IHttpClientFactory>().CreateClient("Almacen"), area));

        string Leer(string clave, int limite, bool recortar = true)
        {
            var valor = configuracion[clave];
            if (recortar) valor = valor?.Trim();
            return !string.IsNullOrWhiteSpace(valor) && valor.Length <= limite
                ? valor : throw new InvalidOperationException($"Configura Almacen:{clave}.");
        }
    }
}
