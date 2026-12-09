using MediatR;
using Microsoft.Extensions.DependencyInjection;
using TAHI_BancoSangre.Aplicacion.Estado;

namespace TAHI_BancoSangre.Tests;

public sealed class ConsultarEstadoTests
{
    [Fact]
    public async Task EnviarConsulta_DevuelveEstadoDeLaApi()
    {
        var services = new ServiceCollection();
        services.AddMediatR(options =>
            options.RegisterServicesFromAssemblyContaining<ConsultarEstadoHandler>());
        await using var provider = services.BuildServiceProvider();
        var sender = provider.GetRequiredService<ISender>();

        var estado = await sender.Send(new ConsultarEstado());

        Assert.Equal(new EstadoApi("Banco de Sangre", "operativa"), estado);
    }

    [Fact]
    public async Task ConsultaCancelada_RespetaCancelacion()
    {
        var handler = new ConsultarEstadoHandler();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            handler.Handle(new ConsultarEstado(), new CancellationToken(canceled: true)));
    }
}
