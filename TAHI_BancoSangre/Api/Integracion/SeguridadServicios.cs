using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace TAHI_BancoSangre.Api.Integracion;

internal sealed record ServicioHospitalario(string Modulo, Guid ActorUid);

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

    private readonly Dictionary<string, ServicioHospitalario> servicios;

    internal SeguridadServicios(IConfigurationSection configuracion)
    {
        Autoridad = configuracion["Autoridad"] ?? "";
        Emisor = configuracion["Emisor"] ?? "";
        Audiencia = configuracion["Audiencia"] ?? "";
        if (!Https(Autoridad) || !Https(Emisor) || string.IsNullOrWhiteSpace(Audiencia))
            throw new InvalidOperationException("Configura autoridad y emisor HTTPS y una audiencia de Integracion.");

        servicios = new Dictionary<string, ServicioHospitalario>(StringComparer.Ordinal);
        var actores = new HashSet<Guid>();
        foreach (var servicio in configuracion.GetSection("Servicios").GetChildren())
        {
            var sujeto = servicio["Sujeto"];
            if (servicio.Key is not ("urgencias" or "quirofano" or "piso-hospitalario")
                || string.IsNullOrWhiteSpace(sujeto)
                || !Guid.TryParse(servicio["ActorUid"], out var actor) || actor == Guid.Empty
                || !actores.Add(actor)
                || !servicios.TryAdd(sujeto, new ServicioHospitalario(servicio.Key, actor)))
            {
                throw new InvalidOperationException("Configura un sujeto y un actor distintos por módulo hospitalario.");
            }
        }
        if (servicios.Count == 0)
            throw new InvalidOperationException("Configura al menos un servicio hospitalario en Integracion.");
    }

    private string Autoridad { get; }
    private string Emisor { get; }
    private string Audiencia { get; }

    internal ServicioHospitalario? Obtener(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true)
            return null;
        var sujetos = principal.FindAll("sub").Take(2).ToArray();
        return sujetos.Length == 1 && servicios.TryGetValue(sujetos[0].Value, out var servicio) ? servicio : null;
    }

    internal bool Autoriza(HttpContext contexto, ClaimsPrincipal principal, string permiso) =>
        contexto.Request.IsHttps && Obtener(principal) is not null
        && principal.FindAll("scope").SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Contains(permiso, StringComparer.Ordinal);

    internal void Registrar(IServiceCollection dependencias)
    {
        dependencias.AddSingleton(this);
        dependencias.AddHttpContextAccessor();
        dependencias.AddAuthentication().AddJwtBearer(Esquema, opciones =>
        {
            opciones.Authority = Autoridad;
            opciones.RequireHttpsMetadata = true;
            opciones.MapInboundClaims = false;
            opciones.IncludeErrorDetails = false;
            opciones.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = Emisor,
                ValidateAudience = true,
                ValidAudience = Audiencia,
                ValidateIssuerSigningKey = true,
                RequireSignedTokens = true,
                RequireExpirationTime = true,
                ValidateLifetime = true,
                ValidTypes = ["at+jwt", "application/at+jwt"],
                ClockSkew = TimeSpan.FromSeconds(30)
            };
            opciones.Events = new JwtBearerEvents
            {
                OnTokenValidated = contexto =>
                {
                    if (!string.Equals(contexto.SecurityToken.Issuer, Emisor, StringComparison.Ordinal))
                        contexto.Fail("Emisor no autorizado.");
                    return Task.CompletedTask;
                }
            };
        });
        var autorizacion = dependencias.AddAuthorizationBuilder();
        foreach (var permiso in new[] { Leer, Solicitar, Recibir, ReportarDestino, SolicitarDevolucion, ReportarEvento })
            autorizacion.AddPolicy(permiso, politica => politica.AddAuthenticationSchemes(Esquema)
                .RequireAuthenticatedUser().RequireAssertion(ctx =>
                    ctx.Resource is HttpContext http && Autoriza(http, ctx.User, permiso)));
    }

    private static bool Https(string valor) =>
        Uri.TryCreate(valor, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0;
}
