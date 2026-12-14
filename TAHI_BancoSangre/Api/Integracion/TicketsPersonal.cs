using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Caching.Memory;

namespace TAHI_BancoSangre.Api.Integracion;

internal sealed class TicketsPersonal(IMemoryCache cache) : ITicketStore
{
    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var clave = Guid.NewGuid().ToString("N");
        await RenewAsync(clave, ticket);
        return clave;
    }

    public Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        cache.Set(("_sesion_personal", key), TicketSerializer.Default.Serialize(ticket),
            ticket.Properties.ExpiresUtc ?? throw new InvalidOperationException("La sesión debe tener vencimiento."));
        return Task.CompletedTask;
    }

    public Task<AuthenticationTicket?> RetrieveAsync(string key) =>
        Task.FromResult(cache.Get<byte[]>(("_sesion_personal", key)) is { } contenido
            ? TicketSerializer.Default.Deserialize(contenido) : null);

    public Task RemoveAsync(string key)
    {
        cache.Remove(("_sesion_personal", key));
        return Task.CompletedTask;
    }
}
