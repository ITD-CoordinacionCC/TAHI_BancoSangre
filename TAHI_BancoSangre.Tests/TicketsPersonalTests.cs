using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Caching.Memory;
using TAHI_BancoSangre.Api.Integracion;

namespace TAHI_BancoSangre.Tests;

public sealed class TicketsPersonalTests
{
    [Fact]
    public async Task ElTicketConTokensQuedaEnServidorYSeEliminaAlCerrar()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var tickets = new TicketsPersonal(cache);
        var ticket = CrearTicket(DateTimeOffset.UtcNow.AddMinutes(15));
        ticket.Properties.StoreTokens([new() { Name = "access_token", Value = "valor-ficticio" }]);

        var llave = await tickets.StoreAsync(ticket);

        Assert.DoesNotContain("valor-ficticio", llave);
        Assert.Equal("valor-ficticio", (await tickets.RetrieveAsync(llave))?.Properties.GetTokenValue("access_token"));
        await tickets.RemoveAsync(llave);
        Assert.Null(await tickets.RetrieveAsync(llave));
    }

    [Fact]
    public async Task UnTicketVencidoNoSeRecupera()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var tickets = new TicketsPersonal(cache);
        var llave = await tickets.StoreAsync(CrearTicket(DateTimeOffset.UtcNow.AddMinutes(-1)));
        Assert.Null(await tickets.RetrieveAsync(llave));
    }

    private static AuthenticationTicket CrearTicket(DateTimeOffset vence) =>
        new(new ClaimsPrincipal(new ClaimsIdentity([new("personalUuid", Guid.NewGuid().ToString())], SesionPersonalSeg.Cookie)),
            new AuthenticationProperties { ExpiresUtc = vence }, SesionPersonalSeg.Cookie);
}
