using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using MediatR;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using TAHI_BancoSangre.Api.Demostracion;
using TAHI_BancoSangre.Aplicacion.Donadores;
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
    private static readonly HashSet<Type> CasosConSql =
    [
        typeof(EvaluarDonadorHandler), typeof(RegistrarExtraccionHandler), typeof(ConsultarEstadisticasDonadoresHandler),
        typeof(RegistrarMuestraHandler), typeof(GuardarResultadoHandler), typeof(ProcesarComponenteHandler),
        typeof(BloquearComponenteHandler), typeof(LiberarComponenteHandler), typeof(ReportarEventoAdversoHandler),
        typeof(RegistrarSeguimientoAdversoHandler), typeof(CerrarEventoAdversoHandler),
        typeof(ConsultarRevisionInventarioHandler), typeof(IngresarUnidadSqlHandler), typeof(CancelarSolicitudHandler),
        typeof(SolicitarDevolucionHandler), typeof(RecibirDevolucionHandler), typeof(ConsultarColaSolicitudesHandler),
        typeof(ReportarTransfusionHandler), typeof(ConsultarConsumoHandler), typeof(ConsultarEntregasSolicitudHandler),
        typeof(RegistrarIncidenciaConservacionHandler), typeof(RegistrarObservacionContingenciaHandler),
        typeof(ConsultarIncidenciaConservacionHandler), typeof(ConsultarDemandaHandler)
    ];

    public static WebApplication Crear(WebApplicationOptions opciones)
    {
        var builder = WebApplication.CreateBuilder(opciones);
        var desarrollo = builder.Environment.IsDevelopment();
        var primaria = builder.Configuration.GetConnectionString("BancoSangre");
        var sqlHabilitado = desarrollo && !string.IsNullOrWhiteSpace(primaria);

        builder.Services.AddMediatR(options =>
        {
            options.RegisterServicesFromAssemblyContaining<ConsultarEstadoHandler>();
            options.TypeEvaluator = tipo => desarrollo
                ? sqlHabilitado || !CasosConSql.Contains(tipo)
                : tipo == typeof(ConsultarEstadoHandler);
        });

        if (desarrollo)
        {
            if (sqlHabilitado)
            {
                if (!Guid.TryParse(builder.Configuration["Persistencia:OperadorDemoUid"], out var operador)
                    || operador == Guid.Empty)
                {
                    throw new InvalidOperationException("Configura Persistencia:OperadorDemoUid para el entorno de desarrollo.");
                }

                var replica = builder.Configuration.GetConnectionString("BancoSangreLectura");
                builder.Services.AddScoped<IDonadores>(_ => new DonadoresSqlServer(primaria!, operador));
                builder.Services.AddScoped<IProcesoDonador>(_ => new ProcesoDonadorSqlServer(primaria!, operador));
                builder.Services.AddScoped<ILaboratorio>(_ => new LaboratorioSqlServer(primaria!, operador));
                builder.Services.AddScoped<IHemovigilancia>(_ => new HemovigilanciaSqlServer(primaria!, operador));
                builder.Services.AddScoped<IProcesamiento>(_ => new ProcesamientoSqlServer(primaria!, operador));
                builder.Services.AddScoped<IIncidenciasConservacion>(_ => new IncidenciasConservacionSqlServer(primaria!, operador));
                builder.Services.AddScoped<IDemandaInventario>(_ => new DemandaInventarioSqlServer(primaria!));
                builder.Services.AddScoped<IRevisionInventario>(_ => new RevisionInventarioSqlServer(primaria!));
                builder.Services.AddScoped(_ => new InventarioSqlServer(primaria!, operador));
                builder.Services.AddScoped<IInventarioLectura>(sp => sp.GetRequiredService<InventarioSqlServer>());
                builder.Services.AddScoped<IIngresoUnidadPersistente>(sp => sp.GetRequiredService<InventarioSqlServer>());
                builder.Services.AddScoped(sp => new SuministroSqlServer(primaria!, operador,
                    sp.GetRequiredService<TimeProvider>()));
                builder.Services.AddScoped<ISolicitudes>(sp => sp.GetRequiredService<SuministroSqlServer>());
                builder.Services.AddScoped<ISuministro>(sp => sp.GetRequiredService<SuministroSqlServer>());
                builder.Services.AddScoped<ICancelacionSolicitud>(sp => sp.GetRequiredService<SuministroSqlServer>());
                builder.Services.AddScoped<IDevoluciones>(_ => new DevolucionesSqlServer(primaria!, operador));
                builder.Services.AddScoped<IColaSolicitudes>(_ => new ColaSolicitudesSqlServer(primaria!));
                builder.Services.AddScoped<IDestinosEntrega>(_ => new DestinosEntregaSqlServer(primaria!, operador));
                builder.Services.AddScoped<IConsumoModulos>(_ => new ConsumoModulosSqlServer(primaria!));
                builder.Services.AddScoped<IEntregasSolicitud>(_ => new EntregasSolicitudSqlServer(primaria!));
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
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddSingleton<BancoSangreEnMemoria>();
            builder.Services.AddSingleton<IInventarioEscritura>(sp => sp.GetRequiredService<BancoSangreEnMemoria>());
            builder.Services.ConfigureHttpJsonOptions(options =>
                options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<EstadoUnidad>(JsonNamingPolicy.CamelCase)));
            builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
        }

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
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

        if (desarrollo)
        {
            app.MapearCasosDemostracion(sqlHabilitado);
        }

        app.UseRateLimiter();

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
