using TAHI_BancoSangre.Aplicacion.Almacen;

namespace TAHI_BancoSangre.Tests;

public sealed class ConfirmarRequisicionTests
{
    [Fact]
    public async Task ReintentoTrasTimeoutReutilizaLosMismosBytesYConservaElAcuse()
    {
        var id = Guid.NewGuid();
        var almacenId = Guid.NewGuid();
        var persistencia = new PersistenciaFicticia(id);
        var envio = new EnvioFicticio(
            new(EstadoEnvioRequisicion.PendienteConfirmacion),
            new(EstadoEnvioRequisicion.Registrada, almacenId, "ALM-1", 200));
        var handler = new ConfirmarRequisicionHandler(persistencia, envio);
        Assert.Equal(EstadoRequisicion.PendienteConfirmacion, (await handler.Handle(new(id), default)).Estado);
        var acuse = await handler.Handle(new(id), default);
        Assert.Equal(EstadoRequisicion.Registrada, acuse.Estado);
        Assert.Equal(almacenId, acuse.AlmacenId);
        Assert.Equal("ALM-1", acuse.Folio);
        Assert.Equal(envio.Peticiones[0], envio.Peticiones[1]);
        Assert.Equal(acuse, await handler.Handle(new(id), default));
        Assert.Equal(2, envio.Peticiones.Count);
    }

    [Fact]
    public async Task ConflictoQuedaEnRevisionYNoSeReenviaAutomaticamente()
    {
        var id = Guid.NewGuid();
        var persistencia = new PersistenciaFicticia(id);
        var envio = new EnvioFicticio(new ResultadoEnvioRequisicion(EstadoEnvioRequisicion.RequiereRevision, CodigoHttp: 409));
        var handler = new ConfirmarRequisicionHandler(persistencia, envio);
        Assert.Equal(EstadoRequisicion.RequiereRevision, (await handler.Handle(new(id), default)).Estado);
        Assert.Equal(EstadoRequisicion.RequiereRevision, (await handler.Handle(new(id), default)).Estado);
        Assert.Single(envio.Peticiones);
    }

    [Fact]
    public async Task UnAcuseIncompletoNoSeRegistraComoExitoso()
    {
        var id = Guid.NewGuid();
        var persistencia = new PersistenciaFicticia(id);
        var envio = new EnvioFicticio(new ResultadoEnvioRequisicion(EstadoEnvioRequisicion.Registrada, Guid.NewGuid(), null, 201));
        var resultado = await new ConfirmarRequisicionHandler(persistencia, envio).Handle(new(id), default);
        Assert.Equal(EstadoRequisicion.PendienteConfirmacion, resultado.Estado);
        Assert.Null(resultado.Folio);
    }

    private sealed class PersistenciaFicticia(Guid uid) : IConfirmacionesRequisicion
    {
        private AcuseRequisicion acuse = new(uid, EstadoRequisicion.PendienteConfirmacion, null, null);
        public Task<EnvioRequisicionPreparado> PrepararAsync(Guid borradorId, CancellationToken cancellationToken) =>
            Task.FromResult(new EnvioRequisicionPreparado(acuse, "{\"borradorId\":\"" + uid + "\"}"));

        public Task<AcuseRequisicion> RegistrarResultadoAsync(Guid borradorId, ResultadoEnvioRequisicion resultado,
            CancellationToken cancellationToken)
        {
            var estado = resultado.Estado switch
            {
                EstadoEnvioRequisicion.Registrada => EstadoRequisicion.Registrada,
                EstadoEnvioRequisicion.RequiereRevision => EstadoRequisicion.RequiereRevision,
                _ => EstadoRequisicion.PendienteConfirmacion
            };
            acuse = new(uid, estado, resultado.Id, resultado.Folio);
            return Task.FromResult(acuse);
        }
    }

    private sealed class EnvioFicticio(params ResultadoEnvioRequisicion[] resultados) : IEnvioRequisicionAlmacen
    {
        public List<byte[]> Peticiones { get; } = [];
        public Task<ResultadoEnvioRequisicion> EnviarAsync(byte[] peticionGuardada, CancellationToken token)
        {
            Peticiones.Add(peticionGuardada.ToArray());
            return Task.FromResult(resultados[Peticiones.Count - 1]);
        }
    }
}
