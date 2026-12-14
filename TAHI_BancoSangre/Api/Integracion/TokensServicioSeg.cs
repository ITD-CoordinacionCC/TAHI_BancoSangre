using System.Net.Http.Headers;
using System.Text.Json;

namespace TAHI_BancoSangre.Api.Integracion;

internal sealed record ClienteServicioSeg(Uri Endpoint, string ClientId, string Secreto);

internal sealed class TokensServicioSeg(IHttpClientFactory clientes, ClienteServicioSeg opciones, TimeProvider reloj)
    : IDisposable
{
    internal const string ClienteHttp = "SegTokens";

    private sealed record Acceso(string Token, DateTimeOffset RenovarEn);
    private readonly SemaphoreSlim bloqueo = new(1);
    private Acceso? actual;

    internal async Task<string> ObtenerAsync(CancellationToken token)
    {
        await bloqueo.WaitAsync(token);
        try
        {
            var ahora = reloj.GetUtcNow();
            if (actual is { } vigente && ahora < vigente.RenovarEn)
                return vigente.Token;

            using var cliente = clientes.CreateClient(ClienteHttp);
            using var datos = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = opciones.ClientId,
                ["client_secret"] = opciones.Secreto
            });
            using var respuesta = await cliente.PostAsync(opciones.Endpoint, datos, token);
            if (!respuesta.IsSuccessStatusCode)
                throw new HttpRequestException("SEG rechazó la solicitud del token.", null, respuesta.StatusCode);

            try
            {
                using var json = JsonDocument.Parse(await respuesta.Content.ReadAsStreamAsync(token));
                var raiz = json.RootElement;
                if (raiz.ValueKind != JsonValueKind.Object ||
                    !raiz.TryGetProperty("access_token", out var acceso) || acceso.ValueKind != JsonValueKind.String ||
                    acceso.GetString() is not { Length: > 0 } valor || valor.Any(char.IsWhiteSpace) ||
                    !raiz.TryGetProperty("token_type", out var tipo) || tipo.ValueKind != JsonValueKind.String ||
                    !string.Equals(tipo.GetString(), "Bearer", StringComparison.OrdinalIgnoreCase) ||
                    !raiz.TryGetProperty("expires_in", out var vence) || vence.ValueKind != JsonValueKind.Number ||
                    !vence.TryGetInt32(out var segundos) || segundos <= 0)
                    throw new HttpRequestException("SEG devolvió un token sin los datos de vigencia requeridos.");

                var renovacion = ahora.AddSeconds(segundos - Math.Min(30, segundos / 5));
                if (renovacion <= reloj.GetUtcNow())
                    throw new HttpRequestException("SEG devolvió un token sin vigencia suficiente.");
                actual = new(valor, renovacion);
                return valor;
            }
            catch (JsonException)
            {
                throw new HttpRequestException("SEG devolvió una respuesta de token inválida.");
            }
        }
        finally
        {
            bloqueo.Release();
        }
    }

    public void Dispose() => bloqueo.Dispose();
}

internal sealed class AutorizacionAlmacenSeg(TokensServicioSeg tokens, Uri origen) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri is not { IsAbsoluteUri: true } destino ||
            Uri.Compare(origen, destino, UriComponents.SchemeAndServer, UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) != 0)
            throw new HttpRequestException("El destino de la petición no es el origen configurado de Almacén.");

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await tokens.ObtenerAsync(cancellationToken));
        return await base.SendAsync(request, cancellationToken);
    }
}
