using System.Security.Claims;

namespace TAHI_BancoSangre.Api.Integracion;

internal sealed class PermisosPersonal
{
    internal const string Consulta = "consulta-inventario";
    internal const string Trazabilidad = "trazabilidad";
    internal const string Revision = "revision-clinica";
    internal const string Inventario = "operar-inventario";
    internal const string Despacho = "despacho";
    internal const string Reportes = "reportes";
    internal const string ConsultarAlmacen = "consultar-almacen";
    internal const string PrepararRequisicion = "preparar-requisicion";
    internal const string ConfirmarRequisicion = "confirmar-requisicion";
    internal const string ClaimActor = "personalUuid";
    private const string Medico = "BS_MEDICO";
    private const string Banco = "BS_PERSONAL_BANCO";
    private const string Admin = "BS_ADMIN";

    private static readonly IReadOnlyDictionary<string, string[]> Laboratorio = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        [Consulta] = [Medico, Banco, Admin],
        [Trazabilidad] = [Medico, Banco],
        [Revision] = [Medico],
        [Inventario] = [Banco],
        [Despacho] = [Banco],
        [Reportes] = [Admin],
        [ConsultarAlmacen] = [Banco, Admin],
        [PrepararRequisicion] = [Banco],
        [ConfirmarRequisicion] = [Admin]
    };

    private readonly IReadOnlyDictionary<string, string[]> matriz;

    internal PermisosPersonal(IConfigurationSection permisos, bool laboratorio = false)
    {
        if (laboratorio)
        {
            matriz = Laboratorio;
            return;
        }

        var reglas = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var seccion in permisos.GetChildren())
        {
            var roles = seccion.Get<string[]>() ?? [];
            if (!Laboratorio.ContainsKey(seccion.Key) || roles.Any(rol => rol is not (Medico or Banco or Admin)))
                throw new InvalidOperationException("La matriz de personal contiene permisos o roles desconocidos.");
            if (roles.Length > 0) reglas.Add(seccion.Key, roles.Distinct(StringComparer.Ordinal).ToArray());
        }
        if (reglas.Count == 0)
            throw new InvalidOperationException("Configura la matriz aprobada de personal antes de habilitar operaciones.");
        matriz = reglas;
    }

    internal void Registrar(IServiceCollection servicios)
    {
        var autorizacion = servicios.AddAuthorizationBuilder();
        foreach (var permiso in Laboratorio.Keys)
        {
            var roles = matriz.GetValueOrDefault(permiso) ?? [];
            autorizacion.AddPolicy(permiso, politica => politica.AddAuthenticationSchemes(SesionPersonalSeg.Cookie)
                .RequireAuthenticatedUser().RequireAssertion(ctx => Actor(ctx.User) is not null && roles.Any(ctx.User.IsInRole)));
        }
    }

    internal string[] Capacidades(ClaimsPrincipal usuario, bool almacen)
    {
        if (Actor(usuario) is null) return [];
        return matriz.Where(par => par.Value.Any(usuario.IsInRole) && (almacen ||
                par.Key is not (ConsultarAlmacen or PrepararRequisicion or ConfirmarRequisicion)))
            .Select(par => par.Key).ToArray();
    }

    internal static Guid? Actor(ClaimsPrincipal usuario)
    {
        var valores = usuario.FindAll(ClaimActor).Take(2).ToArray();
        return usuario.Identity?.IsAuthenticated == true && valores.Length == 1
            && Guid.TryParse(valores[0].Value, out var actor) && actor != Guid.Empty ? actor : null;
    }
}
