using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace TAHI_BancoSangre.Api.Integracion;

internal sealed class PerfilSeg
{
    internal Uri Url { get; }
    internal Uri Metadatos { get; }
    internal string Emisor { get; }
    internal string Audiencia { get; }
    internal bool PermitirHttp { get; }

    internal PerfilSeg(IConfigurationSection configuracion, bool desarrollo)
    {
        PermitirHttp = desarrollo && configuracion.GetValue<bool>("PermitirHttpLaboratorio");
        Url = ValidarUrl(configuracion["Url"], "Seguridad:Url");
        Metadatos = configuracion["MetadataAddress"] is { } direccion
            ? ValidarUrl(direccion, "Seguridad:MetadataAddress")
            : new Uri(Url.AbsoluteUri.TrimEnd('/') + "/.well-known/openid-configuration");
        Emisor = configuracion["Emisor"] ?? "hospital-seguridad";
        Audiencia = configuracion["Audiencia"] ?? "hospital-api";
        if (string.IsNullOrWhiteSpace(Emisor) || string.IsNullOrWhiteSpace(Audiencia))
            throw new InvalidOperationException("Configura el emisor y la audiencia de Seguridad.");
    }

    internal Uri ValidarUrl(string? valor, string campo)
    {
        if (!Uri.TryCreate(valor, UriKind.Absolute, out var url) || url.UserInfo.Length != 0
            || url.Fragment.Length != 0 || url.Query.Length != 0
            || (url.Scheme != Uri.UriSchemeHttps && !(PermitirHttp && url.Scheme == Uri.UriSchemeHttp && url.IsLoopback)))
            throw new InvalidOperationException($"{campo} requiere HTTPS. El laboratorio admite HTTP en loopback.");
        return url;
    }
}

internal sealed class MetadatosSeg(PerfilSeg perfil, bool validarSso = false) : IConfigurationRetriever<OpenIdConnectConfiguration>
{
    public async Task<OpenIdConnectConfiguration> GetConfigurationAsync(
        string address, IDocumentRetriever retriever, CancellationToken cancel)
    {
        var documento = await retriever.GetDocumentAsync(address, cancel);
        var configuracion = OpenIdConnectConfiguration.Create(documento);
        if (!string.Equals(configuracion.Issuer, perfil.Emisor, StringComparison.Ordinal))
            throw new InvalidOperationException("El emisor de Discovery no coincide con Seguridad:Emisor.");

        if (validarSso)
        {
            ValidarOrigen(configuracion.AuthorizationEndpoint, "authorization_endpoint");
            ValidarOrigen(configuracion.TokenEndpoint, "token_endpoint");
            ValidarOrigen(configuracion.EndSessionEndpoint, "end_session_endpoint");
        }

        var jwks = perfil.ValidarUrl(configuracion.JwksUri, "jwks_uri");
        var claves = new JsonWebKeySet(await retriever.GetDocumentAsync(jwks.AbsoluteUri, cancel));
        foreach (var clave in claves.GetSigningKeys())
            configuracion.SigningKeys.Add(clave);

        if (configuracion.SigningKeys.Count == 0)
            throw new InvalidOperationException("SEG no publicó claves de firma utilizables.");
        return configuracion;
    }

    private void ValidarOrigen(string? direccion, string campo)
    {
        var url = perfil.ValidarUrl(direccion, campo);
        if (Uri.Compare(url, perfil.Url, UriComponents.SchemeAndServer, UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) != 0)
            throw new InvalidOperationException($"El origen de {campo} no coincide con Seguridad:Url.");
    }
}
