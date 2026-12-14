using System.Security.Claims;

namespace TAHI_BancoSangre.Api.Integracion;

internal sealed class PermisosPersonal
{
    internal const string Consulta = "consulta-inventario";
    internal const string Trazabilidad = "trazabilidad";
    internal const string Revision = "revision-clinica";
    internal const string Inventario = "operar-inventario";
    internal const string Despacho = "despacho";
    internal const string HistorialDonador = "historial-donador";
    internal const string Donadores = "gestion-donadores";
    internal const string EvaluacionDonador = "evaluar-donador";
    internal const string LaboratorioClinico = "registrar-laboratorio";
    internal const string Cruce = "registrar-cruce";
    internal const string RegistrarRevisionLiberacion = "registrar-revision-liberacion";
    internal const string ResolverDevolucion = "resolver-devoluciones";
    internal const string SolicitarLiberacionUrgente = "solicitar-liberacion-urgente";
    internal const string AutorizarLiberacionUrgente = "autorizar-liberacion-urgente";
    internal const string Devoluciones = "recibir-devoluciones";
    internal const string Hemovigilancia = "hemovigilancia";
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
        [Donadores] = [Banco],
        [EvaluacionDonador] = [Medico],
        [LaboratorioClinico] = [Banco],
        [Cruce] = [Medico],
        [Devoluciones] = [Banco],
        [RegistrarRevisionLiberacion] = [Medico],
        [ResolverDevolucion] = [Medico],
        [SolicitarLiberacionUrgente] = [Medico],
        [AutorizarLiberacionUrgente] = [Banco],
        [Hemovigilancia] = [Medico],
        [Reportes] = [Admin],
        [ConsultarAlmacen] = [Banco, Admin],
        [PrepararRequisicion] = [Banco],
        [ConfirmarRequisicion] = [Admin]
    };

    private readonly IReadOnlyDictionary<string, string[]> matriz;

    internal PermisosPersonal(IConfigurationSection permisos, bool laboratorio = false, bool permitirSuministro = true,
        bool permitirResolucion = false, bool permitirLiberacionUrgente = false, bool permitirRegistrarRevision = false)
    {
        var reglas = laboratorio ? new Dictionary<string, string[]>(Laboratorio, StringComparer.Ordinal)
            : new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var seccion in laboratorio ? [] : permisos.GetChildren())
        {
            var roles = seccion.Get<string[]>() ?? [];
            if (!Laboratorio.ContainsKey(seccion.Key) || roles.Any(rol => rol is not (Medico or Banco or Admin)))
                throw new InvalidOperationException("La matriz de personal contiene permisos o roles desconocidos.");
            if (roles.Length > 0) reglas.Add(seccion.Key, roles.Distinct(StringComparer.Ordinal).ToArray());
        }
        if (reglas.Count == 0)
            throw new InvalidOperationException("Configura la matriz aprobada de personal antes de habilitar operaciones.");
        if (!permitirSuministro)
        {
            reglas.Remove(Cruce);
            reglas.Remove(Despacho);
        }
        if (!permitirRegistrarRevision) reglas.Remove(RegistrarRevisionLiberacion);
        if (!permitirResolucion) reglas.Remove(ResolverDevolucion);
        if (!permitirLiberacionUrgente)
        {
            reglas.Remove(SolicitarLiberacionUrgente);
            reglas.Remove(AutorizarLiberacionUrgente);
        }
        matriz = reglas;
    }

    private bool TienePermiso(ClaimsPrincipal usuario, string permiso) =>
        Actor(usuario) is not null && (matriz.GetValueOrDefault(permiso) ?? []).Any(usuario.IsInRole);

    internal void Registrar(IServiceCollection servicios)
    {
        var autorizacion = servicios.AddAuthorizationBuilder();
        autorizacion.AddPolicy(HistorialDonador, politica => politica.AddAuthenticationSchemes(SesionPersonalSeg.Cookie)
            .RequireAuthenticatedUser().RequireAssertion(ctx =>
                TienePermiso(ctx.User, Donadores) || TienePermiso(ctx.User, EvaluacionDonador)));
        autorizacion.AddPolicy("consultar-devolucion", politica => politica.AddAuthenticationSchemes(SesionPersonalSeg.Cookie)
            .RequireAuthenticatedUser().RequireAssertion(ctx => TienePermiso(ctx.User, Devoluciones) || TienePermiso(ctx.User, ResolverDevolucion)));
        autorizacion.AddPolicy("consultar-liberacion-urgente", politica => politica.AddAuthenticationSchemes(SesionPersonalSeg.Cookie)
            .RequireAuthenticatedUser().RequireAssertion(ctx => TienePermiso(ctx.User, SolicitarLiberacionUrgente)
                || TienePermiso(ctx.User, AutorizarLiberacionUrgente)));
        foreach (var permiso in Laboratorio.Keys)
        {
            autorizacion.AddPolicy(permiso, politica => politica.AddAuthenticationSchemes(SesionPersonalSeg.Cookie)
                .RequireAuthenticatedUser().RequireAssertion(ctx => TienePermiso(ctx.User, permiso)));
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
