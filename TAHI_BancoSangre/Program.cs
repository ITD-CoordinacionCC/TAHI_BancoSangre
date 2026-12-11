using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using MediatR;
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
        typeof(SolicitarDevolucionHandler), typeof(RecibirDevolucionHandler), typeof(ConsultarDevolucionHandler), typeof(ConsultarColaSolicitudesHandler),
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

    public static WebApplication Crear(WebApplicationOptions opciones)
    {
        var builder = WebApplication.CreateBuilder(opciones);
        var desarrollo = builder.Environment.IsDevelopment();
        var primaria = builder.Configuration.GetConnectionString("BancoSangre");
        var sqlHabilitado = desarrollo && !string.IsNullOrWhiteSpace(primaria);
        var operacionesClinicasDemo = sqlHabilitado && builder.Configuration.GetValue<bool>("Demostracion:OperacionesClinicas");
        var almacenHabilitado = sqlHabilitado && builder.Configuration.GetValue<bool>("Almacen:Habilitado");
        var integracion = builder.Configuration.GetValue<bool>("Integracion:Habilitada")
            ? new SeguridadServicios(builder.Configuration.GetSection("Integracion"))
            : null;
        if (integracion is not null)
        {
            if (string.IsNullOrWhiteSpace(primaria))
                throw new InvalidOperationException("La integración hospitalaria requiere la conexión SQL primaria.");
            integracion.Registrar(builder.Services);
        }

        builder.Services.AddMediatR(options =>
        {
            options.RegisterServicesFromAssemblyContaining<ConsultarEstadoHandler>();
            options.TypeEvaluator = tipo => (almacenHabilitado ||
                    (tipo != typeof(ConfirmarRequisicionHandler) && tipo != typeof(ConsultarInsumoHandler)))
                && (operacionesClinicasDemo || (tipo != typeof(LiberacionAnticipadaDemoHandler) && tipo != typeof(ResolverDevolucionDemoHandler)))
                && (desarrollo
                ? sqlHabilitado || !CasosConSql.Contains(tipo)
                : tipo == typeof(ConsultarEstadoHandler) || (integracion is not null && CasosIntegracion.Contains(tipo)));
        });

        builder.Services.AddSingleton(TimeProvider.System);
        Guid operadorDemo = default;
        if (desarrollo)
        {
            if (sqlHabilitado)
            {
                if (!Guid.TryParse(builder.Configuration["Persistencia:OperadorDemoUid"], out operadorDemo)
                    || operadorDemo == Guid.Empty)
                {
                    throw new InvalidOperationException("Configura Persistencia:OperadorDemoUid para el entorno de desarrollo.");
                }
                var operador = operadorDemo;
                if (operacionesClinicasDemo)
                {
                    if (!Guid.TryParse(builder.Configuration["Demostracion:MedicoUrgenciasUid"], out var medico)
                        || medico == Guid.Empty || medico == operador)
                        throw new InvalidOperationException("Configura un médico ficticio distinto del operador para la demostración clínica.");
                    builder.Services.AddScoped<ILiberacionAnticipadaDemo>(_ => new LiberacionAnticipadaDemoSqlServer(primaria!, medico, operador));
                }

                var replica = builder.Configuration.GetConnectionString("BancoSangreLectura");
                builder.Services.AddScoped<IDonadores>(_ => new DonadoresSqlServer(primaria!, operador));
                builder.Services.AddScoped<IProcesoDonador>(_ => new ProcesoDonadorSqlServer(primaria!, operador));
                builder.Services.AddScoped<ILaboratorio>(_ => new LaboratorioSqlServer(primaria!, operador));
                builder.Services.AddScoped<IProcesamiento>(_ => new ProcesamientoSqlServer(primaria!, operador));
                builder.Services.AddScoped<IIncidenciasConservacion>(_ => new IncidenciasConservacionSqlServer(primaria!, operador));
                builder.Services.AddScoped<IDemandaInventario>(_ => new DemandaInventarioSqlServer(primaria!));
                builder.Services.AddScoped(_ => new BorradoresRequisicionSqlServer(primaria!, operador));
                builder.Services.AddScoped<IBorradoresRequisicion>(sp => sp.GetRequiredService<BorradoresRequisicionSqlServer>());
                builder.Services.AddScoped<IConfirmacionesRequisicion>(sp => sp.GetRequiredService<BorradoresRequisicionSqlServer>());
                builder.Services.AddScoped<IRevisionInventario>(_ => new RevisionInventarioSqlServer(primaria!));
                builder.Services.AddScoped(_ => new InventarioSqlServer(primaria!, operador));
                builder.Services.AddScoped<IInventarioLectura>(sp => sp.GetRequiredService<InventarioSqlServer>());
                builder.Services.AddScoped<IIngresoUnidadPersistente>(sp => sp.GetRequiredService<InventarioSqlServer>());
                builder.Services.AddScoped<IControlInventario>(sp => sp.GetRequiredService<ControlOperativoSqlServer>());
                builder.Services.AddScoped<IControlRefrigeracion>(sp => sp.GetRequiredService<ControlOperativoSqlServer>());
                if (almacenHabilitado)
                    ConfiguracionAlmacen.Registrar(builder);
                builder.Services.AddScoped<IColaSolicitudes>(_ => new ColaSolicitudesSqlServer(primaria!));
                builder.Services.AddScoped<IConsumoModulos>(_ => new ConsumoModulosSqlServer(primaria!));
                builder.Services.AddScoped<IEstadisticasDonadores>(
                    _ => new EstadisticasDonadoresSqlServer(string.IsNullOrWhiteSpace(replica) ? primaria! : replica));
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
            builder.Services.ConfigureHttpJsonOptions(options =>
                options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<EstadoUnidad>(JsonNamingPolicy.CamelCase)));
            builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
        }

        if (sqlHabilitado || integracion is not null)
        {
            Guid Actor(IServiceProvider servicios)
            {
                var contexto = servicios.GetService<IHttpContextAccessor>()?.HttpContext;
                if (integracion is not null && contexto is not null && contexto.Request.Path.StartsWithSegments("/api/v1"))
                    return integracion.Obtener(contexto.User)?.ActorUid
                        ?? throw new InvalidOperationException("El servicio debe estar autorizado antes de usar SQL.");
                return operadorDemo != Guid.Empty ? operadorDemo
                    : throw new InvalidOperationException("No hay actor de servicio disponible.");
            }
            builder.Services.AddScoped(sp => new SuministroSqlServer(primaria!, Actor(sp), sp.GetRequiredService<TimeProvider>()));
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

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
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

        if (desarrollo && (integracion is null || builder.Configuration.GetValue<bool>("Integracion:PermitirDemoLocal")))
        {
            app.MapearCasosDemostracion(sqlHabilitado, operacionesClinicasDemo, almacenHabilitado);
        }

        if (integracion is not null)
        {
            app.UseWhen(ctx => ctx.Request.Path.StartsWithSegments("/api/v1"), rama =>
                rama.UseStatusCodePages(async pagina =>
                {
                    var contexto = pagina.HttpContext;
                    await EndpointsHospitalarios.Problema(contexto.Response.StatusCode).ExecuteAsync(contexto);
                }));
            app.UseAuthentication();
        }
        app.UseRateLimiter();
        if (integracion is not null)
        {
            app.UseAuthorization();
            app.MapearIntegracionHospitalaria(integracion);
        }

        var claveAvisos = builder.Configuration["Avisos:Clave"];
        if (sqlHabilitado && claveAvisos is { Length: >= 32 })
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
