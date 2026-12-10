using System.Text.Json;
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

AplicacionWeb.Crear(new WebApplicationOptions { Args = args }).Run();

public static class AplicacionWeb
{
    public static WebApplication Crear(WebApplicationOptions opciones)
    {
        var builder = WebApplication.CreateBuilder(opciones);
        var desarrollo = builder.Environment.IsDevelopment();

        builder.Services.AddMediatR(options =>
        {
            options.RegisterServicesFromAssemblyContaining<ConsultarEstadoHandler>();
            if (!desarrollo)
            {
                options.TypeEvaluator = tipo => tipo == typeof(ConsultarEstadoHandler);
            }
        });

        if (desarrollo)
        {
            builder.Services.AddSingleton<IDonadores, DonadoresEnMemoria>();
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddSingleton<BancoSangreEnMemoria>();
            builder.Services.AddSingleton<IInventarioLectura>(sp => sp.GetRequiredService<BancoSangreEnMemoria>());
            builder.Services.AddSingleton<IInventarioEscritura>(sp => sp.GetRequiredService<BancoSangreEnMemoria>());
            builder.Services.AddSingleton<ISolicitudes>(sp => sp.GetRequiredService<BancoSangreEnMemoria>());
            builder.Services.AddSingleton<ISuministro>(sp => sp.GetRequiredService<BancoSangreEnMemoria>());
            builder.Services.ConfigureHttpJsonOptions(options =>
                options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<EstadoUnidad>(JsonNamingPolicy.CamelCase)));
            builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
        }

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            foreach (var politica in new[] { "estado", EndpointsDemostracion.PoliticaLimite })
            {
                options.AddPolicy(politica, context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        context.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "sin-ip",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 60,
                            Window = TimeSpan.FromMinutes(1)
                        }));
            }
        });

        var app = builder.Build();

        if (desarrollo)
        {
            app.MapearCasosDemostracion();
        }

        app.UseRateLimiter();

        app.MapGet("/api/estado", async (ISender sender, CancellationToken cancellationToken) =>
            Results.Ok(await sender.Send(new ConsultarEstado(), cancellationToken)))
            .RequireRateLimiting("estado");

        return app;
    }
}
