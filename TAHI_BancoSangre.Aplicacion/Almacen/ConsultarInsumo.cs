using MediatR;

namespace TAHI_BancoSangre.Aplicacion.Almacen;

public sealed record ConsultarInsumo(string? Clave) : IRequest<ResultadoConsultaInsumo>;

public sealed class ConsultarInsumoHandler(IConsultaInsumoAlmacen almacen)
    : IRequestHandler<ConsultarInsumo, ResultadoConsultaInsumo>
{
    public Task<ResultadoConsultaInsumo> Handle(ConsultarInsumo datos, CancellationToken token)
    {
        var clave = Entrada.Texto(datos.Clave, "clave");
        if (clave.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw new EntradaInvalida("clave", "Usa letras ASCII, números, guion o guion bajo.");
        return almacen.ConsultarAsync(clave, token);
    }
}
