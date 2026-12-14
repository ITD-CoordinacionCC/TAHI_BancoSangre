using System.Net;
using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using MediatR;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using TAHI_BancoSangre.Api.Demostracion;
using TAHI_BancoSangre.Api.Integracion;
using TAHI_BancoSangre.Aplicacion.Donadores;
using TAHI_BancoSangre.Aplicacion.Almacen;
using TAHI_BancoSangre.Aplicacion.Estado;
using TAHI_BancoSangre.Aplicacion.Inventario;
using TAHI_BancoSangre.Dominio.Inventario;
using TAHI_BancoSangre.Aplicacion.Solicitudes;
using TAHI_BancoSangre.Aplicacion.Suministro;
using TAHI_BancoSangre.Infraestructura.Demostracion;
using TAHI_BancoSangre.Infraestructura.SqlServer;

AplicacionWeb.Crear(new WebApplicationOptions { Args = args }).Run();

public static class AplicacionWeb
{
    private static readonly HashSet<Type> CasosIntegracion =
    [
        typeof(RecibirSolicitudHandler), typeof(RecibirAdicionalHandler), typeof(ConsultarSolicitudHandler),
        typeof(ConsultarEntregasSolicitudHandler), typeof(SuministroHandler), typeof(ConfirmarRecepcionPorEntregaHandler),
        typeof(ReportarTransfusionHandler), typeof(SolicitarDevolucionHandler), typeof(ReportarEventoAdversoHandler),
        typeof(ModificarSolicitudHandler), typeof(CancelarSolicitudHandler)
    ];

    private static readonly HashSet<Type> CasosConSql =
    [
        typeof(EvaluarDonadorHandler), typeof(RegistrarExtraccionHandler), typeof(ConsultarEstadisticasDonadoresHandler),
        typeof(RegistrarMuestraHandler), typeof(GuardarResultadoHandler), typeof(ProcesarComponenteHandler),
        typeof(BloquearComponenteHandler), typeof(LiberarComponenteHandler), typeof(ReportarEventoAdversoHandler),
        typeof(RegistrarSeguimientoAdversoHandler), typeof(CerrarEventoAdversoHandler),
        typeof(ConsultarRevisionInventarioHandler), typeof(IngresarUnidadSqlHandler), typeof(CancelarSolicitudHandler),
        typeof(SolicitarDevolucionHandler), typeof(RecibirDevolucionHandler), typeof(ConsultarDevolucionHandler), typeof(ResolverDevolucionHandler), typeof(ConsultarColaSolicitudesHandler),
        typeof(ReportarTransfusionHandler), typeof(ConsultarConsumoHandler),
        typeof(RegistrarIncidenciaConservacionHandler), typeof(RegistrarObservacionContingenciaHandler),
        typeof(ConsultarIncidenciaConservacionHandler), typeof(ConsultarDemandaHandler),
        typeof(ConfirmarRecepcionHandler), typeof(ConfirmarRecepcionPorEntregaHandler),
        typeof(GuardarBorradorRequisicionHandler), typeof(ConfirmarRequisicionHandler), typeof(ConsultarInsumoHandler),
        typeof(TrasladarUnidadHandler), typeof(DarBajaUnidadHandler), typeof(ConciliarInventarioHandler),
        typeof(ConsultarAlertasCaducidadHandler), typeof(ConsultarTrazabilidadUnidadHandler),
        typeof(RegistrarLecturaTemperaturaHandler), typeof(ConsultarTemperaturaHandler), typeof(ConsultarEquipoRefrigeracionHandler),
        typeof(ResolverIncidenciaConservacionHandler), typeof(ConfirmarRespaldoRefrigeracionHandler),
        typeof(ModificarSolicitudHandler), typeof(RevisarSolicitudHandler)
    ];

    private static readonly HashSet<Type> CasosPersonal =
    [
        typeof(RecibirDevolucionHandler), typeof(ConsultarDevolucionHandler), typeof(ResolverDevolucionHandler),
        typeof(RegistrarSeguimientoAdversoHandler), typeof(CerrarEventoAdversoHandler),
        typeof(IngresarUnidadSqlHandler), typeof(ProcesarComponenteHandler),
        typeof(BloquearComponenteHandler), typeof(LiberarComponenteHandler), typeof(RegistrarRevisionLiberacionHandler),
        typeof(RegistrarDonadorHandler), typeof(ConsultarHistorialDonadorHandler), typeof(EvaluarDonadorHandler),
        typeof(RegistrarExtraccionHandler), typeof(RegistrarMuestraHandler), typeof(GuardarResultadoHandler),
        typeof(ConsultarEstadisticasDonadoresHandler),
        typeof(ConsultarInventarioHandler), typeof(ConsultarAlertasCaducidadHandler), typeof(ConsultarEquipoRefrigeracionHandler),
        typeof(ConsultarTemperaturaHandler), typeof(ConsultarTrazabilidadUnidadHandler), typeof(ConsultarColaSolicitudesHandler),
        typeof(RevisarSolicitudHandler), typeof(ResolverIncidenciaConservacionHandler), typeof(TrasladarUnidadHandler),
        typeof(ConciliarInventarioHandler), typeof(DarBajaUnidadHandler), typeof(RegistrarLecturaTemperaturaHandler),
        typeof(RegistrarIncidenciaConservacionHandler), typeof(ConfirmarRespaldoRefrigeracionHandler),
        typeof(SuministroHandler), typeof(ConsultarConsumoHandler), typeof(ConsultarDemandaHandler),
        typeof(ConsultarInsumoHandler), typeof(GuardarBorradorRequisicionHandler), typeof(ConfirmarRequisicionHandler)
    ];

    private static string? LeerProtocolo(IConfiguration configuracion, string clave)
    {
        var version = configuracion[clave]?.Trim().ToUpperInvariant();
        if (version is not null && (version.Length is < 1 or > 40 || version.StartsWith("DEMO", StringComparison.Ordinal)
            || version.Any(caracter => !char.IsAsciiLetterOrDigit(caracter) && caracter is not ('-' or '_' or '.'))))
            throw new InvalidOperationException($"Configura una versión de protocolo aprobada en {clave}.");
        return version;
    }

    public static WebApplication Crear(WebApplicationOptions opciones)
    {
        var builder = WebApplication.CreateBuilder(opciones);
        var desarrollo = builder.Environment.IsDevelopment();
        var primaria = builder.Configuration.GetConnectionString("BancoSangre");
        var sqlHabilitado = desarrollo && !string.IsNullOrWhiteSpace(primaria);
        var operacionesClinicasDemo = sqlHabilitado && builder.Configuration.GetValue<bool>("Demostracion:OperacionesClinicas");
        var integracion = builder.Configuration.GetValue<bool>("Integracion:Habilitada")
            ? new SeguridadServicios(builder.Configuration, desarrollo)
            : null;
        var sesionPersonal = builder.Configuration.GetValue<bool>("Seguridad:Personal:Habilitada")
            ? new SesionPersonalSeg(builder.Configuration, desarrollo)
            : null;
        var laboratorioPersonal = builder.Configuration.GetValue<bool>("Seguridad:Personal:OperacionesLaboratorio");
        var operacionesPersonal = laboratorioPersonal ||
            builder.Configuration.GetValue<bool>("Seguridad:Personal:OperacionesHabilitadas");
        if (laboratorioPersonal && !desarrollo)
            throw new InvalidOperationException("La matriz de laboratorio solo está disponible en Development.");
        if (operacionesPersonal && (sesionPersonal is null || string.IsNullOrWhiteSpace(primaria)))
            throw new InvalidOperationException("Las operaciones del personal requieren sesión SEG y conexión SQL primaria.");
        var protocoloCruce = LeerProtocolo(builder.Configuration, "Suministro:ProtocoloCruce");
        var protocoloDevolucion = LeerProtocolo(builder.Configuration, "Suministro:ProtocoloDevolucion");
        var protocoloUrgencias = LeerProtocolo(builder.Configuration, "Suministro:ProtocoloUrgencias");
        var protocoloRevision = LeerProtocolo(builder.Configuration, "Suministro:ProtocoloRevisionLiberacion");
        var pruebaAbo = LeerProtocolo(builder.Configuration, "Suministro:CodigoPruebaAbo");
        var pruebaRh = LeerProtocolo(builder.Configuration, "Suministro:CodigoPruebaRh");
        if (protocoloRevision is not null && (pruebaAbo is null || pruebaRh is null || pruebaAbo == pruebaRh))
            throw new InvalidOperationException("Configura los códigos aprobados de grupo ABO y Rh para registrar revisiones.");
        var revisionLiberacion = operacionesPersonal && protocoloRevision is not null;
        var matrizPersonal = operacionesPersonal
            ? new PermisosPersonal(builder.Configuration.GetSection("Seguridad:Personal:Permisos"), laboratorioPersonal,
                permitirSuministro: laboratorioPersonal || protocoloCruce is not null,
                permitirResolucion: protocoloDevolucion is not null, permitirLiberacionUrgente: protocoloUrgencias is not null, permitirRegistrarRevision: revisionLiberacion)
            : null;
        var claveAvisos = builder.Configuration["Avisos:Clave"];
        var avisosHabilitados = (sqlHabilitado || operacionesPersonal) && claveAvisos is { Length: >= 32 };
        var almacenHabilitado = (sqlHabilitado || operacionesPersonal) && builder.Configuration.GetValue<bool>("Almacen:Habilitado");
        var proxyConfiable = builder.Configuration["Seguridad:ProxyConfiable"];
        if (proxyConfiable is not null)
        {
            if (!IPAddress.TryParse(proxyConfiable, out var direccionProxy))
                throw new InvalidOperationException("Seguridad:ProxyConfiable debe contener la IP del proxy autorizado.");
            builder.Services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                options.ForwardLimit = 1;
                options.KnownIPNetworks.Clear();
                options.KnownProxies.Clear();
                options.KnownProxies.Add(direccionProxy);
            });
        }
        if (integracion is not null)
        {
            if (string.IsNullOrWhiteSpace(primaria))
                throw new InvalidOperationException("La integración hospitalaria requiere la conexión SQL primaria.");
            integracion.Registrar(builder.Services);
        }
        sesionPersonal?.Registrar(builder.Services, matrizPersonal);

        builder.Services.AddMediatR(options =>
        {
            options.RegisterServicesFromAssemblyContaining<ConsultarEstadoHandler>();
            options.TypeEvaluator = tipo => (almacenHabilitado ||
                    (tipo != typeof(ConfirmarRequisicionHandler) && tipo != typeof(ConsultarInsumoHandler)))
                && (revisionLiberacion || tipo != typeof(RegistrarRevisionLiberacionHandler))
                && (operacionesClinicasDemo || tipo != typeof(LiberacionAnticipadaDemoHandler) || (operacionesPersonal && protocoloUrgencias is not null))
                && (desarrollo
                ? sqlHabilitado || !CasosConSql.Contains(tipo)
                : tipo == typeof(ConsultarEstadoHandler) || (integracion is not null && CasosIntegracion.Contains(tipo))
                    || (operacionesPersonal && CasosPersonal.Contains(tipo))
                    || (operacionesPersonal && protocoloUrgencias is not null && tipo == typeof(LiberacionAnticipadaDemoHandler))
                    || (avisosHabilitados && tipo == typeof(ConsultarRevisionInventarioHandler)));
        });

        builder.Services.AddSingleton(TimeProvider.System);
        Guid operadorDemo = default;
        Guid medicoDemo = default;
        if (operacionesClinicasDemo || (operacionesPersonal && protocoloUrgencias is not null))
            builder.Services.AddScoped<ILiberacionAnticipadaDemo>(sp =>
            {
                var http = sp.GetService<IHttpContextAccessor>()?.HttpContext;
                if (http?.Request.Path.StartsWithSegments("/api/personal") == true)
                {
                    var actor = Actor(sp);
                    return new LiberacionAnticipadaDemoSqlServer(primaria!, actor, actor, protocoloUrgencias);
                }
                return new LiberacionAnticipadaDemoSqlServer(primaria!, medicoDemo, operadorDemo);
            });
        Guid Actor(IServiceProvider servicios)
        {
            var contexto = servicios.GetService<IHttpContextAccessor>()?.HttpContext;
            if (contexto is not null && operacionesPersonal && contexto.Request.Path.StartsWithSegments("/api/personal"))
                return PermisosPersonal.Actor(contexto.User)
                    ?? throw new InvalidOperationException("La operación requiere un UID de operador autenticado.");
            if (contexto is not null && integracion is not null && contexto.Request.Path.StartsWithSegments("/api/v1"))
                return integracion.Obtener(contexto.User)?.ActorUid
                    ?? throw new InvalidOperationException("El servicio debe estar autorizado antes de usar SQL.");
            return operadorDemo != Guid.Empty ? operadorDemo
                : throw new InvalidOperationException("No hay actor disponible para SQL.");
        }

        if (desarrollo)
        {
            if (sqlHabilitado)
            {
                if (!Guid.TryParse(builder.Configuration["Persistencia:OperadorDemoUid"], out operadorDemo)
                    || operadorDemo == Guid.Empty)
                {
                    throw new InvalidOperationException("Configura Persistencia:OperadorDemoUid para el entorno de desarrollo.");
                }
                if (operacionesClinicasDemo)
                {
                    if (!Guid.TryParse(builder.Configuration["Demostracion:MedicoUrgenciasUid"], out var medico)
                        || medico == Guid.Empty || medico == operadorDemo)
                        throw new InvalidOperationException("Configura un médico ficticio distinto del operador para la demostración clínica.");
                    medicoDemo = medico;
                }

            }
            else
            {
                builder.Services.AddSingleton<IDonadores, DonadoresEnMemoria>();
                builder.Services.AddSingleton<IInventarioLectura>(sp => sp.GetRequiredService<BancoSangreEnMemoria>());
                builder.Services.AddSingleton<ISolicitudes>(sp => sp.GetRequiredService<BancoSangreEnMemoria>());
                builder.Services.AddSingleton<ISuministro>(sp => sp.GetRequiredService<BancoSangreEnMemoria>());
            }
            builder.Services.AddSingleton<BancoSangreEnMemoria>();
            builder.Services.AddSingleton<IInventarioEscritura>(sp => sp.GetRequiredService<BancoSangreEnMemoria>());
            builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
        }

        if (desarrollo || operacionesPersonal)
            builder.Services.ConfigureHttpJsonOptions(options =>
                options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<EstadoUnidad>(JsonNamingPolicy.CamelCase)));

        if (sqlHabilitado || operacionesPersonal)
        {
            var replica = builder.Configuration.GetConnectionString("BancoSangreLectura");
            builder.Services.AddScoped<IDonadores>(sp => new DonadoresSqlServer(primaria!, Actor(sp)));
            builder.Services.AddScoped<IProcesoDonador>(sp => new ProcesoDonadorSqlServer(primaria!, Actor(sp)));
            builder.Services.AddScoped<ILaboratorio>(sp => new LaboratorioSqlServer(primaria!, Actor(sp)));
            builder.Services.AddScoped<IEstadisticasDonadores>(
                _ => new EstadisticasDonadoresSqlServer(string.IsNullOrWhiteSpace(replica) ? primaria! : replica));
            builder.Services.AddScoped(sp => new InventarioSqlServer(primaria!, Actor(sp)));
            builder.Services.AddScoped<IInventarioLectura>(sp => sp.GetRequiredService<InventarioSqlServer>());
            builder.Services.AddScoped<IIngresoUnidadPersistente>(sp => sp.GetRequiredService<InventarioSqlServer>());
            builder.Services.AddScoped<IProcesamiento>(sp => new ProcesamientoSqlServer(primaria!, Actor(sp)));
            builder.Services.AddScoped<IControlInventario>(sp => sp.GetRequiredService<ControlOperativoSqlServer>());
            builder.Services.AddScoped<IControlRefrigeracion>(sp => sp.GetRequiredService<ControlOperativoSqlServer>());
            builder.Services.AddScoped<IIncidenciasConservacion>(sp => new IncidenciasConservacionSqlServer(primaria!, Actor(sp)));
            builder.Services.AddScoped<IDemandaInventario>(_ => new DemandaInventarioSqlServer(primaria!));
            builder.Services.AddScoped<IColaSolicitudes>(_ => new ColaSolicitudesSqlServer(primaria!));
            builder.Services.AddScoped<IConsumoModulos>(_ => new ConsumoModulosSqlServer(primaria!));
            builder.Services.AddScoped(sp => new BorradoresRequisicionSqlServer(primaria!, Actor(sp)));
            builder.Services.AddScoped<IBorradoresRequisicion>(sp => sp.GetRequiredService<BorradoresRequisicionSqlServer>());
            builder.Services.AddScoped<IConfirmacionesRequisicion>(sp => sp.GetRequiredService<BorradoresRequisicionSqlServer>());
            if (almacenHabilitado) ConfiguracionAlmacen.Registrar(builder);
        }

        if (sqlHabilitado || operacionesPersonal || integracion is not null)
        {
            builder.Services.AddScoped(sp =>
            {
                var ruta = sp.GetService<IHttpContextAccessor>()?.HttpContext?.Request.Path;
                var protocolo = ruta?.StartsWithSegments("/api/personal") == true ? protocoloCruce : null;
                return new SuministroSqlServer(primaria!, Actor(sp), sp.GetRequiredService<TimeProvider>(), protocolo);
            });
            builder.Services.AddScoped(sp => new ControlOperativoSqlServer(primaria!, Actor(sp)));
            builder.Services.AddScoped<ICambiosSolicitud>(sp => sp.GetRequiredService<ControlOperativoSqlServer>());
            builder.Services.AddScoped<ICancelacionSolicitud>(sp => sp.GetRequiredService<SuministroSqlServer>());
            builder.Services.AddScoped<ISolicitudes>(sp => sp.GetRequiredService<SuministroSqlServer>());
            builder.Services.AddScoped<ISuministro>(sp => sp.GetRequiredService<SuministroSqlServer>());
            builder.Services.AddScoped(sp => new RecepcionesEntregaSqlServer(primaria!, Actor(sp)));
            builder.Services.AddScoped<IRecepcionesEntrega>(sp => sp.GetRequiredService<RecepcionesEntregaSqlServer>());
            builder.Services.AddScoped<IRecepcionPorEntrega>(sp => sp.GetRequiredService<RecepcionesEntregaSqlServer>());
            builder.Services.AddScoped<IDestinosEntrega>(sp => new DestinosEntregaSqlServer(primaria!, Actor(sp)));
            builder.Services.AddScoped<IDevoluciones>(sp => new DevolucionesSqlServer(primaria!, Actor(sp)));
            builder.Services.AddScoped<IHemovigilancia>(sp => new HemovigilanciaSqlServer(primaria!, Actor(sp)));
        }

        if (revisionLiberacion)
            builder.Services.AddScoped<IRegistroRevisionLiberacion>(sp =>
                new RegistroRevisionLiberacionSqlServer(primaria!, Actor(sp), protocoloRevision!, pruebaAbo!, pruebaRh!));

        if (avisosHabilitados || sqlHabilitado)
            builder.Services.AddScoped<IRevisionInventario>(_ => new RevisionInventarioSqlServer(primaria!));

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            if (sesionPersonal is not null)
                options.AddPolicy(SesionPersonalSeg.Limite, contexto =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        contexto.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "sin-ip",
                        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
            if (integracion is not null)
            {
                options.AddPolicy(SeguridadServicios.Limite, contexto =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        integracion.Obtener(contexto.User)?.ActorUid.ToString() ??
                            contexto.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "sin-ip",
                        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
            }
            var limiteDemo = desarrollo && int.TryParse(builder.Configuration["Demostracion:LimitePorMinuto"], out var limite)
                ? Math.Clamp(limite, 1, 1000) : 60;
            foreach (var politica in new[] { "estado", EndpointsDemostracion.PoliticaLimite })
            {
                options.AddPolicy(politica, context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        context.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "sin-ip",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = politica == EndpointsDemostracion.PoliticaLimite ? limiteDemo : 60,
                            Window = TimeSpan.FromMinutes(1)
                        }));
            }
        });

        var app = builder.Build();
        if (proxyConfiable is not null)
            app.UseForwardedHeaders();

        if (integracion is not null && builder.Configuration.GetValue<bool>("Documentacion:Habilitada"))
        {
            app.UseSwaggerUI(opciones =>
            {
                opciones.DocumentTitle = "Integración de Banco de Sangre";
                opciones.SwaggerEndpoint("./banco-sangre.openapi.yml", "Banco de Sangre");
                opciones.ConfigObject.PersistAuthorization = false;
                opciones.ConfigObject.ValidatorUrl = "none";
            });
            app.MapGet("/swagger/banco-sangre.openapi.yml", () => Results.Stream(
                typeof(AplicacionWeb).Assembly.GetManifestResourceStream("BancoSangre.ContratoHospitalario")!,
                "application/yaml"));
        }

        if (desarrollo && ((!operacionesPersonal && integracion is null) ||
            builder.Configuration.GetValue<bool>("Integracion:PermitirDemoLocal")))
        {
            app.MapearCasosDemostracion(sqlHabilitado, operacionesClinicasDemo, almacenHabilitado);
        }

        if (integracion is not null)
        {
            app.UseWhen(ctx => ctx.Request.Path.StartsWithSegments("/api/v1"), rama =>
            {
                rama.Use(async (contexto, siguiente) =>
                {
                    await siguiente(contexto);
                    app.Logger.LogInformation("Integración hospitalaria {Ruta} respondió {Estado}; correlación {Correlacion}.",
                        (contexto.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "sin-ruta",
                        contexto.Response.StatusCode, contexto.TraceIdentifier);
                });
                rama.UseStatusCodePages(async pagina =>
                {
                    var contexto = pagina.HttpContext;
                    await EndpointsHospitalarios.Problema(contexto.Response.StatusCode).ExecuteAsync(contexto);
                });
            });
        }
        sesionPersonal?.UsarOrigen(app);
        if (integracion is not null || sesionPersonal is not null)
            app.UseAuthentication();
        app.UseRateLimiter();
        if (integracion is not null || sesionPersonal is not null)
            app.UseAuthorization();
        if (integracion is not null)
            app.MapearIntegracionHospitalaria(integracion);
        sesionPersonal?.Mapear(app, matrizPersonal, almacenHabilitado, avisosHabilitados);
        if (operacionesPersonal)
            app.MapearOperacionesPersonal(almacenHabilitado, protocoloDevolucion, protocoloUrgencias is not null, revisionLiberacion);

        if (avisosHabilitados)
        {
            var esperada = SHA256.HashData(Encoding.UTF8.GetBytes("Bearer " + claveAvisos));
            app.MapGet("/api/interno/inventario/revision", async (
                HttpContext contexto, ISender sender, CancellationToken token) =>
            {
                var ip = contexto.Connection.RemoteIpAddress;
                if (ip is null || !System.Net.IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip))
                    return Results.NotFound();
                var recibida = SHA256.HashData(Encoding.UTF8.GetBytes(contexto.Request.Headers.Authorization.ToString()));
                if (!CryptographicOperations.FixedTimeEquals(esperada, recibida))
                    return Results.Unauthorized();
                contexto.Response.Headers.CacheControl = "no-store";
                try
                {
                    return Results.Ok(await sender.Send(new ConsultarRevisionInventario(), token));
                }
                catch (System.Data.Common.DbException)
                {
                    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                }
            }).RequireRateLimiting("estado");
        }

        app.MapGet("/api/estado", async (ISender sender, CancellationToken cancellationToken) =>
            Results.Ok(await sender.Send(new ConsultarEstado(), cancellationToken)))
            .RequireRateLimiting("estado");

        return app;
    }
}
