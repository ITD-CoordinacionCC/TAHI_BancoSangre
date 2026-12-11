using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
var clave = builder.Configuration["Avisos:Clave"];
var destino = builder.Configuration["Avisos:Api"] ?? "http://127.0.0.1:5080";
if (clave is not { Length: >= 32 }
    || !Uri.TryCreate(destino, UriKind.Absolute, out var api) || !api.IsLoopback
    || api.Scheme is not ("https" or "http") || api.UserInfo.Length != 0)
{
    throw new InvalidOperationException("Configura Avisos:Clave y el endpoint local Avisos:Api.");
}

builder.Services.AddHttpClient("Revision", cliente =>
{
    cliente.BaseAddress = api;
    cliente.Timeout = TimeSpan.FromSeconds(3);
    cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", clave);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
builder.Services.AddSingleton<RevisionActual>();
builder.Services.AddHostedService<ConsultarApi>();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.AddConcurrencyLimiter("conexiones", limite =>
    {
        limite.PermitLimit = 32;
        limite.QueueLimit = 0;
    });
});

var app = builder.Build();
var origenPermitido = builder.Configuration["Avisos:Origen"];
if (!builder.Environment.IsDevelopment() && (!Uri.TryCreate(origenPermitido, UriKind.Absolute, out var origenPublico)
    || origenPublico.Scheme != Uri.UriSchemeHttps || origenPublico.GetLeftPart(UriPartial.Authority) != origenPermitido))
{
    throw new InvalidOperationException("Configura Avisos:Origen con el origen HTTPS público exacto.");
}
app.UseWebSockets();
app.UseRateLimiter();
app.MapGet("/ws/inventario", async (HttpContext contexto, RevisionActual revision) =>
{
    var ip = contexto.Connection.RemoteIpAddress;
    if (ip is null || !IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip))
    {
        contexto.Response.StatusCode = 404;
        return;
    }
    var origen = contexto.Request.Headers.Origin.ToString();
    var permiteSinOrigen = builder.Environment.IsDevelopment() && origen.Length == 0;
    if (!permiteSinOrigen && !string.Equals(origen, origenPermitido, StringComparison.Ordinal))
    {
        contexto.Response.StatusCode = 403;
        return;
    }
    if (!contexto.WebSockets.IsWebSocketRequest)
    {
        contexto.Response.StatusCode = 400;
        return;
    }

    using var socket = await contexto.WebSockets.AcceptWebSocketAsync();
    using var sesion = CancellationTokenSource.CreateLinkedTokenSource(contexto.RequestAborted);
    sesion.CancelAfter(TimeSpan.FromMinutes(15));
    // El cliente solo puede cerrar la conexión. No hay comandos por WebSocket.
    var cierre = socket.ReceiveAsync(new byte[1].AsMemory(), sesion.Token).AsTask();
    using var reloj = new PeriodicTimer(TimeSpan.FromSeconds(1));
    long enviada = -1;
    try
    {
        while (!cierre.IsCompleted && !sesion.IsCancellationRequested)
        {
            var actual = revision.Leer();
            if (actual >= 0 && actual != enviada)
            {
                await socket.SendAsync("""{"tipo":"inventario.actualizado"}"""u8.ToArray().AsMemory(),
                    WebSocketMessageType.Text, true, sesion.Token);
                enviada = actual;
            }
            var espera = reloj.WaitForNextTickAsync(sesion.Token).AsTask();
            if (await Task.WhenAny(espera, cierre) == cierre)
                break;
            await espera;
        }
        if (cierre.IsCompletedSuccessfully)
        {
            var motivo = cierre.Result.MessageType == WebSocketMessageType.Close
                ? WebSocketCloseStatus.NormalClosure : WebSocketCloseStatus.PolicyViolation;
            using var plazo = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await socket.CloseOutputAsync(motivo, null, plazo.Token);
        }
    }
    catch (OperationCanceledException)
    {
        socket.Abort();
    }
    catch (WebSocketException)
    {
        socket.Abort();
    }
    finally
    {
        await sesion.CancelAsync();
        try { await cierre; } catch (OperationCanceledException) { } catch (WebSocketException) { }
    }
}).RequireRateLimiting("conexiones");

app.Run();

file sealed class RevisionActual
{
    private long revision = -1;
    public long Leer() => Interlocked.Read(ref revision);
    public void Actualizar(long valor) => Interlocked.Exchange(ref revision, valor);
}

file sealed class ConsultarApi(IHttpClientFactory clientes, RevisionActual revision, ILogger<ConsultarApi> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var reloj = new PeriodicTimer(TimeSpan.FromSeconds(5));
        do
        {
            try
            {
                using var cliente = clientes.CreateClient("Revision");
                var actual = await cliente.GetFromJsonAsync<long>("/api/interno/inventario/revision", stoppingToken);
                revision.Actualizar(actual);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested &&
                error is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
            {
                logger.LogDebug("La API de inventario no respondió con una revisión válida.");
            }
        } while (await reloj.WaitForNextTickAsync(stoppingToken));
    }
}
