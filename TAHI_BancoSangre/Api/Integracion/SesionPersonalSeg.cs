using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace TAHI_BancoSangre.Api.Integracion;

internal sealed class SesionPersonalSeg
{
    internal const string Cookie = "SesionBancoSangre";
    internal const string Oidc = "PersonalSeg";
    internal const string Limite = "sesion-personal";
    private const string Prefijo = "/api/personal";
    private const string Retorno = "/signin-oidc";
    private const string RetornoSalida = "/signout-callback-oidc";
    private const string Actor = "personalUuid";
    private static readonly HashSet<string> RolesBanco = new(StringComparer.Ordinal)
        { "BS_MEDICO", "BS_ADMIN", "BS_PERSONAL_BANCO" };

    private readonly PerfilSeg perfil;
    private readonly Uri origen;
    private readonly string cliente;
    private readonly string secreto;
    private readonly CookieSecurePolicy politicaCookie;

    internal SesionPersonalSeg(IConfiguration config, bool desarrollo)
    {
        perfil = new(config.GetSection("Seguridad"), desarrollo);
        origen = perfil.ValidarUrl(config["Seguridad:Personal:UrlPublica"], "Seguridad:Personal:UrlPublica");
        if (origen.AbsolutePath != "/")
            throw new InvalidOperationException("Seguridad:Personal:UrlPublica debe ser el origen de Banco de Sangre.");
        cliente = Requerido("ClientId");
        secreto = Requerido("ClientSecret");
        politicaCookie = origen.Scheme == Uri.UriSchemeHttps ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;

        string Requerido(string clave) => config[$"Seguridad:Personal:{clave}"] is { } valor && !string.IsNullOrWhiteSpace(valor)
            ? valor : throw new InvalidOperationException($"Configura Seguridad:Personal:{clave}.");
    }

    internal void Registrar(IServiceCollection servicios, PermisosPersonal? matriz = null)
    {
        servicios.AddMemoryCache();
        servicios.AddHttpContextAccessor();
        servicios.AddSingleton<TicketsPersonal>();
        servicios.AddSingleton(this);
        servicios.AddAuthentication()
            .AddCookie(Cookie, opciones =>
            {
                opciones.Cookie.Name = NombreCookie("bs-personal");
                opciones.Cookie.Path = "/";
                opciones.Cookie.HttpOnly = true;
                opciones.Cookie.SecurePolicy = politicaCookie;
                opciones.Cookie.SameSite = SameSiteMode.Lax;
                opciones.SlidingExpiration = false;
                opciones.ExpireTimeSpan = TimeSpan.FromHours(1);
                opciones.Events.OnRedirectToLogin = ctx => Responder(ctx.HttpContext, StatusCodes.Status401Unauthorized);
                opciones.Events.OnRedirectToAccessDenied = ctx => Responder(ctx.HttpContext, StatusCodes.Status403Forbidden);
            })
            .AddOpenIdConnect(Oidc, opciones =>
            {
                opciones.SignInScheme = Cookie;
                opciones.SignOutScheme = Cookie;
                opciones.Authority = perfil.Url.AbsoluteUri.TrimEnd('/');
                opciones.MetadataAddress = perfil.Metadatos.AbsoluteUri;
                opciones.RequireHttpsMetadata = !perfil.PermitirHttp;
                opciones.ClientId = cliente;
                opciones.ClientSecret = secreto;
                opciones.ResponseType = OpenIdConnectResponseType.Code;
                opciones.ResponseMode = OpenIdConnectResponseMode.Query;
                opciones.UsePkce = true;
                opciones.Scope.Clear();
                opciones.Scope.Add("openid");
                opciones.CallbackPath = Retorno;
                opciones.SignedOutCallbackPath = RetornoSalida;
                opciones.MapInboundClaims = false;
                opciones.SaveTokens = true;
                opciones.GetClaimsFromUserInfoEndpoint = false;
                opciones.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
                opciones.NonceCookie.SecurePolicy = politicaCookie;
                opciones.CorrelationCookie.SecurePolicy = politicaCookie;
                opciones.NonceCookie.SameSite = SameSiteMode.Lax;
                opciones.CorrelationCookie.SameSite = SameSiteMode.Lax;
                opciones.BackchannelHttpHandler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
                opciones.TokenValidationParameters = Validacion(cliente);
                opciones.Events.OnTokenValidated = ValidarOperadorAsync;
                opciones.Events.OnRemoteFailure = contexto =>
                {
                    contexto.HandleResponse();
                    return Responder(contexto.HttpContext, StatusCodes.Status403Forbidden);
                };
                opciones.Events.OnRedirectToIdentityProviderForSignOut = contexto =>
                {
                    contexto.ProtocolMessage.IdTokenHint = null;
                    contexto.ProtocolMessage.ClientId = cliente;
                    return Task.CompletedTask;
                };
            });

        servicios.AddOptions<CookieAuthenticationOptions>(Cookie)
            .Configure<TicketsPersonal>((opciones, tickets) => opciones.SessionStore = tickets);
        servicios.PostConfigure<OpenIdConnectOptions>(Oidc, opciones =>
        {
            if (opciones.Backchannel is null) return;
            var transporte = new HttpDocumentRetriever(opciones.Backchannel) { RequireHttps = !perfil.PermitirHttp };
            opciones.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                perfil.Metadatos.AbsoluteUri, new MetadatosSeg(perfil, validarSso: true), transporte)
            {
                AutomaticRefreshInterval = opciones.AutomaticRefreshInterval,
                RefreshInterval = opciones.RefreshInterval
            };
        });
        servicios.AddAuthorizationBuilder().AddPolicy(Cookie, politica => politica.AddAuthenticationSchemes(Cookie)
            .RequireAuthenticatedUser().RequireClaim(Actor).RequireRole(RolesBanco));
        servicios.AddAntiforgery(opciones =>
        {
            opciones.HeaderName = "X-BS-CSRF";
            opciones.Cookie.Name = NombreCookie("bs-csrf");
            opciones.Cookie.HttpOnly = true;
            opciones.Cookie.Path = "/";
            opciones.Cookie.SecurePolicy = politicaCookie;
            opciones.Cookie.SameSite = SameSiteMode.Lax;
        });
        matriz?.Registrar(servicios);
    }

    internal void UsarOrigen(WebApplication app)
    {
        app.UseWhen(ctx => ctx.Request.Path.StartsWithSegments(Prefijo) || ctx.Request.Path == Retorno ||
            ctx.Request.Path == RetornoSalida, rama => rama.Use(async (contexto, siguiente) =>
        {
            contexto.Response.Headers.CacheControl = "no-store";
            var ip = contexto.Connection.RemoteIpAddress;
            if (ip?.IsIPv4MappedToIPv6 == true) ip = ip.MapToIPv4();
            if (!Uri.TryCreate($"{contexto.Request.Scheme}://{contexto.Request.Host}", UriKind.Absolute, out var recibido)
                || Uri.Compare(recibido, origen, UriComponents.SchemeAndServer, UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) != 0
                || (!contexto.Request.IsHttps && (ip is null || !IPAddress.IsLoopback(ip))))
            {
                await Responder(contexto, StatusCodes.Status403Forbidden);
                return;
            }
            await siguiente(contexto);
        }));
    }

    internal void Mapear(WebApplication app, PermisosPersonal? matriz, bool almacen, bool avisosInventario = false)
    {
        var rutas = app.MapGroup(Prefijo).RequireRateLimiting(Limite);
        rutas.MapGet("/inicio", () => Results.Challenge(new AuthenticationProperties { RedirectUri = "/" }, [Oidc]));
        rutas.MapGet("/sesion", (HttpContext contexto, IAntiforgery csrf) =>
        {
            var roles = contexto.User.FindAll("rol").Select(claim => claim.Value).ToArray();
            return Results.Ok(new
            {
                personalUuid = contexto.User.FindFirstValue(Actor),
                nombre = contexto.User.Identity?.Name,
                roles,
                capacidades = matriz?.Capacidades(contexto.User, almacen) ?? [],
                avisosInventario,
                tokenCsrf = csrf.GetAndStoreTokens(contexto).RequestToken
            });
        }).RequireAuthorization(Cookie);
        rutas.MapPost("/salida", async (HttpContext contexto, IAntiforgery csrf) =>
        {
            try { await csrf.ValidateRequestAsync(contexto); }
            catch (AntiforgeryValidationException)
            {
                return Results.Problem(statusCode: 400, title: "No se pudo validar la solicitud de cierre.");
            }

            await contexto.SignOutAsync(Cookie);
            return Results.SignOut(new AuthenticationProperties { RedirectUri = "/" }, [Oidc]);
        }).RequireAuthorization(Cookie);
    }

    private async Task ValidarOperadorAsync(TokenValidatedContext contexto)
    {
        var id = contexto.Principal;
        var acceso = contexto.TokenEndpointResponse?.AccessToken;
        if (id is null || string.IsNullOrWhiteSpace(acceso) ||
            contexto.Options.ConfigurationManager is not { } gestor ||
            !Guid.TryParse(ValorUnico(id, Actor), out var actor) || actor == Guid.Empty)
        {
            contexto.Fail("Identidad de personal incompleta.");
            return;
        }

        var config = await gestor.GetConfigurationAsync(contexto.HttpContext.RequestAborted);
        var parametros = Validacion(perfil.Audiencia);
        parametros.IssuerSigningKeys = config.SigningKeys;
        var resultado = await new JsonWebTokenHandler().ValidateTokenAsync(acceso, parametros);
        if (!resultado.IsValid || resultado.ClaimsIdentity is null)
        {
            contexto.Fail("Token de acceso de personal inválido.");
            return;
        }

        var identidad = new ClaimsPrincipal(resultado.ClaimsIdentity);
        var roles = identidad.FindAll("rol").Select(c => c.Value).Distinct(StringComparer.Ordinal).ToArray();
        var sujeto = ValorUnico(id, "sub");
        var rolesBanco = roles.Where(RolesBanco.Contains).ToArray();
        if (sujeto is null || !string.Equals(sujeto, ValorUnico(identidad, "sub"), StringComparison.Ordinal)
            || !Guid.TryParse(ValorUnico(identidad, Actor), out var actorAcceso) || actorAcceso != actor
            || roles.Contains("SERVICIO", StringComparer.Ordinal) || rolesBanco.Length == 0)
        {
            contexto.Fail("SEG no otorgó acceso de personal de Banco de Sangre.");
            return;
        }

        var claims = new List<Claim> { new("sub", sujeto), new(Actor, actor.ToString()) };
        if (ValorUnico(id, "preferred_username") is { } nombre)
            claims.Add(new("preferred_username", nombre));
        claims.AddRange(rolesBanco.Select(rol => new Claim("rol", rol)));
        contexto.Principal = new(new ClaimsIdentity(claims, Cookie, "preferred_username", "rol"));
        var vencimiento = new DateTimeOffset(resultado.SecurityToken.ValidTo, TimeSpan.Zero);
        contexto.Properties!.ExpiresUtc = vencimiento;
    }

    private TokenValidationParameters Validacion(string audiencia) => new()
    {
        ValidateIssuer = true,
        ValidIssuer = perfil.Emisor,
        IssuerValidator = (emisor, _, _) => string.Equals(emisor, perfil.Emisor, StringComparison.Ordinal)
            ? emisor : throw new SecurityTokenInvalidIssuerException("Emisor no autorizado."),
        ValidateAudience = true,
        ValidAudience = audiencia,
        IgnoreTrailingSlashWhenValidatingAudience = false,
        ValidateIssuerSigningKey = true,
        RequireSignedTokens = true,
        RequireExpirationTime = true,
        ValidateLifetime = true,
        ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
        ValidTypes = ["JWT"],
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = "preferred_username",
        RoleClaimType = "rol"
    };

    private string NombreCookie(string nombre) => politicaCookie == CookieSecurePolicy.Always ? $"__Host-{nombre}" : nombre;

    private static string? ValorUnico(ClaimsPrincipal identidad, string nombre)
    {
        var valores = identidad.FindAll(nombre).Take(2).ToArray();
        return valores.Length == 1 && !string.IsNullOrWhiteSpace(valores[0].Value) ? valores[0].Value : null;
    }

    private static Task Responder(HttpContext contexto, int estado) =>
        Results.Problem(statusCode: estado, title: estado == 401 ? "Inicia sesión con Seguridad." : "Acceso de personal denegado.")
            .ExecuteAsync(contexto);
}
