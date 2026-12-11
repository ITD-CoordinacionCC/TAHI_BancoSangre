using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace TAHI_BancoSangre.Api.Integracion;

internal sealed record ServicioHospitalario(string Modulo, string ModuloSeg, Guid ActorUid, IReadOnlySet<string> Permisos);

internal sealed class SeguridadServicios
{
    internal const string Leer = "banco-sangre.lectura";
    internal const string Solicitar = "banco-sangre.solicitudes";
    internal const string Recibir = "banco-sangre.recepciones";
    internal const string ReportarDestino = "banco-sangre.destinos";
    internal const string SolicitarDevolucion = "banco-sangre.devoluciones";
    internal const string ReportarEvento = "banco-sangre.hemovigilancia";
    internal const string Esquema = "ServicioHospitalario";
    internal const string Limite = "integracion-hospitalaria";

    private static readonly string[] PermisosValidos =
        [Leer, Solicitar, Recibir, ReportarDestino, SolicitarDevolucion, ReportarEvento];

    private readonly Dictionary<string, ServicioHospitalario> servicios = new(StringComparer.Ordinal);
    private readonly PerfilSeg seguridad;

    internal SeguridadServicios(IConfiguration configuracion, bool desarrollo)
    {
        seguridad = new PerfilSeg(configuracion.GetSection("Seguridad"), desarrollo);
        var actores = new HashSet<Guid>();
        foreach (var servicio in configuracion.GetSection("Integracion:Servicios").GetChildren())
        {
            var cliente = servicio["ClientId"];
            var modulo = servicio["Modulo"];
            var moduloSeg = servicio["ModuloSeg"];
            var permisos = servicio.GetSection("Permisos").Get<string[]>() ?? [];
            if (modulo is not ("urgencias" or "quirofano" or "piso-hospitalario")
                || string.IsNullOrWhiteSpace(cliente) || string.IsNullOrWhiteSpace(moduloSeg)
                || !Guid.TryParse(servicio["ActorUid"], out var actor) || actor == Guid.Empty
                || permisos.Any(permiso => !PermisosValidos.Contains(permiso, StringComparer.Ordinal))
                || !actores.Add(actor)
                || !servicios.TryAdd(cliente, new(modulo, moduloSeg, actor, permisos.ToHashSet(StringComparer.Ordinal))))
            {
                throw new InvalidOperationException("Configura cliente, módulo, módulo de SEG, actor y permisos válidos para cada servicio.");
            }
        }
        if (servicios.Count == 0)
            throw new InvalidOperationException("Configura al menos un servicio hospitalario en Integracion.");
    }

    internal ServicioHospitalario? Obtener(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true ||
            !string.Equals(ClaimUnico(principal, "rol"), "SERVICIO", StringComparison.Ordinal))
            return null;

        var cliente = ClaimUnico(principal, "client_id");
        return cliente is not null && string.Equals(cliente, ClaimUnico(principal, "sub"), StringComparison.Ordinal)
            && servicios.TryGetValue(cliente, out var servicio)
            && string.Equals(servicio.ModuloSeg, ClaimUnico(principal, "modulo"), StringComparison.Ordinal)
            ? servicio : null;
    }

    internal bool Autoriza(HttpContext contexto, ClaimsPrincipal principal, string permiso) =>
        TransporteAutorizado(contexto) && Obtener(principal)?.Permisos.Contains(permiso) == true;

    internal void Registrar(IServiceCollection dependencias)
    {
        dependencias.AddSingleton(this);
        dependencias.AddHttpContextAccessor();
        dependencias.AddAuthentication(Esquema).AddJwtBearer(Esquema, opciones =>
        {
            opciones.Authority = seguridad.Url.AbsoluteUri.TrimEnd('/');
            opciones.MetadataAddress = seguridad.Metadatos.AbsoluteUri;
            opciones.RequireHttpsMetadata = !seguridad.PermitirHttp;
            opciones.MapInboundClaims = false;
            opciones.IncludeErrorDetails = false;
            opciones.SaveToken = false;
            opciones.BackchannelHttpHandler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
            opciones.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = seguridad.Emisor,
                ValidateAudience = true,
                ValidAudience = seguridad.Audiencia,
                IgnoreTrailingSlashWhenValidatingAudience = false,
                ValidateIssuerSigningKey = true,
                RequireSignedTokens = true,
                RequireExpirationTime = true,
                ValidateLifetime = true,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                ValidTypes = ["JWT"],
                RoleClaimType = "rol",
                ClockSkew = TimeSpan.FromSeconds(30)
            };
            opciones.Events = new JwtBearerEvents
            {
                OnTokenValidated = contexto =>
                {
                    if (!string.Equals(contexto.SecurityToken.Issuer, seguridad.Emisor, StringComparison.Ordinal))
                        contexto.Fail("Emisor no autorizado.");
                    return Task.CompletedTask;
                }
            };
        });
        // JwtBearer configura el cliente HTTP. Este gestor valida el emisor antes de descargar las claves.
        dependencias.PostConfigure<JwtBearerOptions>(Esquema, opciones =>
        {
            if (opciones.Backchannel is null) return;
            var transporte = new HttpDocumentRetriever(opciones.Backchannel) { RequireHttps = !seguridad.PermitirHttp };
            opciones.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                seguridad.Metadatos.AbsoluteUri, new MetadatosSeg(seguridad), transporte)
            {
                AutomaticRefreshInterval = opciones.AutomaticRefreshInterval,
                RefreshInterval = opciones.RefreshInterval
            };
        });

        var autorizacion = dependencias.AddAuthorizationBuilder();
        foreach (var permiso in PermisosValidos)
            autorizacion.AddPolicy(permiso, politica => politica.AddAuthenticationSchemes(Esquema)
                .RequireAuthenticatedUser().RequireAssertion(ctx =>
                    ctx.Resource is HttpContext http && Autoriza(http, ctx.User, permiso)));
    }

    private bool TransporteAutorizado(HttpContext contexto)
    {
        if (contexto.Request.IsHttps) return true;
        var ip = contexto.Connection.RemoteIpAddress;
        var direccion = ip?.IsIPv4MappedToIPv6 == true ? ip.MapToIPv4() : ip;
        return seguridad.PermitirHttp && direccion is not null && IPAddress.IsLoopback(direccion)
            && Uri.TryCreate($"http://{contexto.Request.Host}", UriKind.Absolute, out var host) && host.IsLoopback;
    }

    private static string? ClaimUnico(ClaimsPrincipal principal, string nombre)
    {
        var valores = principal.FindAll(nombre).Take(2).ToArray();
        return valores.Length == 1 && !string.IsNullOrWhiteSpace(valores[0].Value) ? valores[0].Value : null;
    }
}
