using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Inventario;

public sealed record RegistrarLecturaTemperatura(Guid EquipoUid, Guid EventoUid, DateTimeOffset MedidaUtc,
    decimal Celsius, string? Origen) : IRequest;
public sealed record ConsultarTemperatura(Guid EquipoUid) : IRequest<TemperaturaEquipo>;
public sealed record ConsultarEquipoRefrigeracion(Guid EquipoUid) : IRequest<EquipoRefrigeracion>;
public sealed record ResolverIncidenciaConservacion(Guid IncidenciaUid, Guid UnidadUid, Guid OperacionUid,
    string? Disposicion, string? Evidencia) : IRequest;
public sealed record ConfirmarRespaldoRefrigeracion(Guid IncidenciaUid, Guid OperacionUid,
    string? Resultado, bool? EquipoRecuperado, string? Evidencia) : IRequest;

public sealed record LecturaTemperatura(DateTimeOffset MedidaUtc, decimal Celsius, string Origen);
public sealed record DatosTemperatura(LecturaTemperatura? Lectura, bool? EnRango, int VigenciaMinutos);
public sealed record TemperaturaEquipo(Guid EquipoUid, string Estado, LecturaTemperatura? Lectura, bool? EnRango);
public sealed record MantenimientoEquipo(string Tipo, string Resultado, DateTimeOffset? ProgramadoUtc,
    DateTimeOffset? RealizadoUtc, string? Notas);
public sealed record EquipoRefrigeracion(Guid EquipoUid, string Nombre, string Estado, string Respaldo,
    IReadOnlyList<MantenimientoEquipo> Mantenimientos);

public interface IControlRefrigeracion
{
    Task RegistrarLecturaAsync(RegistrarLecturaTemperatura datos, CancellationToken token);
    Task<DatosTemperatura> TemperaturaAsync(Guid equipoUid, CancellationToken token);
    Task<EquipoRefrigeracion> EquipoAsync(Guid equipoUid, CancellationToken token);
    Task ResolverIncidenciaAsync(ResolverIncidenciaConservacion datos, CancellationToken token);
    Task ConfirmarRespaldoAsync(ConfirmarRespaldoRefrigeracion datos, CancellationToken token);
}

public sealed class RegistrarLecturaTemperaturaHandler(IControlRefrigeracion refrigeracion, TimeProvider reloj)
    : IRequestHandler<RegistrarLecturaTemperatura>
{
    public Task Handle(RegistrarLecturaTemperatura datos, CancellationToken token)
    {
        Entrada.Uid(datos.EquipoUid, "equipoUid");
        Entrada.Uid(datos.EventoUid, "eventoUid");
        if (datos.MedidaUtc == default || datos.MedidaUtc > reloj.GetUtcNow())
            throw new EntradaInvalida("medidaUtc", "Captura una fecha de medición válida que no esté en el futuro.");
        if (datos.Celsius is < -9999.99m or > 9999.99m || decimal.Round(datos.Celsius, 2) != datos.Celsius)
            throw new EntradaInvalida("celsius", "Captura una temperatura con hasta dos decimales.");
        return refrigeracion.RegistrarLecturaAsync(datos with
        {
            MedidaUtc = datos.MedidaUtc.ToUniversalTime(),
            Origen = Entrada.Codigo(datos.Origen, "origen", 40)
        }, token);
    }
}

public sealed class ConsultarTemperaturaHandler(IControlRefrigeracion refrigeracion, TimeProvider reloj)
    : IRequestHandler<ConsultarTemperatura, TemperaturaEquipo>
{
    public async Task<TemperaturaEquipo> Handle(ConsultarTemperatura datos, CancellationToken token)
    {
        var uid = Entrada.Uid(datos.EquipoUid, "equipoUid");
        var actual = await refrigeracion.TemperaturaAsync(uid, token);
        var estado = actual.Lectura switch
        {
            null => "SIN_LECTURA",
            var lectura when lectura.MedidaUtc <= reloj.GetUtcNow().AddMinutes(-actual.VigenciaMinutos) => "DESACTUALIZADA",
            _ when actual.EnRango is null => "SIN_RANGO_CONFIGURADO",
            _ => actual.EnRango.Value ? "EN_RANGO" : "FUERA_DE_RANGO"
        };
        return new(uid, estado, actual.Lectura, actual.EnRango);
    }
}

public sealed class ConsultarEquipoRefrigeracionHandler(IControlRefrigeracion refrigeracion)
    : IRequestHandler<ConsultarEquipoRefrigeracion, EquipoRefrigeracion>
{
    public Task<EquipoRefrigeracion> Handle(ConsultarEquipoRefrigeracion datos, CancellationToken token) =>
        refrigeracion.EquipoAsync(Entrada.Uid(datos.EquipoUid, "equipoUid"), token);
}

public sealed class ResolverIncidenciaConservacionHandler(IControlRefrigeracion refrigeracion)
    : IRequestHandler<ResolverIncidenciaConservacion>
{
    public Task Handle(ResolverIncidenciaConservacion datos, CancellationToken token)
    {
        Entrada.Uid(datos.IncidenciaUid, "incidenciaUid");
        Entrada.Uid(datos.UnidadUid, "unidadUid");
        Entrada.Uid(datos.OperacionUid, "operacionUid");
        var disposicion = Entrada.Codigo(datos.Disposicion, "disposicion", 20);
        if (disposicion is not ("MANTENER_BLOQUEO" or "LEVANTAR_BLOQUEO" or "BAJA"))
            throw new EntradaInvalida("disposicion", "Indica una disposición admitida.");
        return refrigeracion.ResolverIncidenciaAsync(datos with
        { Disposicion = disposicion, Evidencia = Entrada.Texto(datos.Evidencia, "evidencia", 500) }, token);
    }
}

public sealed class ConfirmarRespaldoRefrigeracionHandler(IControlRefrigeracion refrigeracion)
    : IRequestHandler<ConfirmarRespaldoRefrigeracion>
{
    public Task Handle(ConfirmarRespaldoRefrigeracion datos, CancellationToken token)
    {
        Entrada.Uid(datos.IncidenciaUid, "incidenciaUid");
        Entrada.Uid(datos.OperacionUid, "operacionUid");
        var resultado = Entrada.Codigo(datos.Resultado, "resultado", 20);
        if (resultado is not ("ACTIVE" or "FAILED") || datos.EquipoRecuperado is null ||
            (resultado == "FAILED" && datos.EquipoRecuperado == true))
            throw new EntradaInvalida("resultado", "La confirmación requiere un resultado y un estado de recuperación coherentes.");
        return refrigeracion.ConfirmarRespaldoAsync(datos with
        { Resultado = resultado, Evidencia = Entrada.Texto(datos.Evidencia, "evidencia", 500) }, token);
    }
}
