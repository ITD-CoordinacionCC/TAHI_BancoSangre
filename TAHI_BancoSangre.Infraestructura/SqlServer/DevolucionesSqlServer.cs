using System.Data;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class DevolucionesSqlServer(string primaria, Guid operador) : IDevoluciones
{
    public async Task<Registro<Guid>> SolicitarAsync(string modulo, Guid entrega, Guid unidad, Guid origen, string motivo, CancellationToken token)
    {
        await using var conexion = new SqlConnection(primaria);
        await using var cmd = new SqlCommand("req.RequestUnitReturn", conexion) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.Add("@modulo", SqlDbType.VarChar, 20).Value = modulo switch
        {
            "urgencias" => "URGENCIAS", "quirofano" => "QUIROFANO", "piso-hospitalario" => "PISO_HOSPITALARIO",
            _ => throw new EntradaInvalida("modulo", "El módulo no está habilitado.")
        };
        cmd.Parameters.Add("@entrega", SqlDbType.UniqueIdentifier).Value = entrega;
        cmd.Parameters.Add("@unidad", SqlDbType.UniqueIdentifier).Value = unidad;
        cmd.Parameters.Add("@origen", SqlDbType.UniqueIdentifier).Value = origen;
        cmd.Parameters.Add("@motivo", SqlDbType.NVarChar, 500).Value = motivo;
        try
        {
            await conexion.OpenAsync(token);
            await using var lector = await cmd.ExecuteReaderAsync(token);
            await lector.ReadAsync(token);
            return new Registro<Guid>((EstadoRegistro)lector.GetInt32(1), lector.GetGuid(0));
        }
        catch (SqlException error) when (error.Number is 51230 or 51231 or 51232) { throw Traducir(error.Number); }
    }

    public async Task<bool> RecibirAsync(Guid devolucion, Guid operacion, string condicion, CancellationToken token)
    {
        await using var conexion = new SqlConnection(primaria);
        await using var cmd = new SqlCommand("req.ReceiveUnitReturn", conexion) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.Add("@devolucion", SqlDbType.UniqueIdentifier).Value = devolucion;
        cmd.Parameters.Add("@operacion", SqlDbType.UniqueIdentifier).Value = operacion;
        cmd.Parameters.Add("@condicion", SqlDbType.NVarChar, 500).Value = condicion;
        cmd.Parameters.Add("@operador", SqlDbType.UniqueIdentifier).Value = operador;
        try
        {
            await conexion.OpenAsync(token);
            return (int)(await cmd.ExecuteScalarAsync(token))! == 0;
        }
        catch (SqlException error) when (error.Number is 51230 or 51231 or 51232) { throw Traducir(error.Number); }
    }

    private static Exception Traducir(int numero) => numero switch
    {
        51230 => new EntradaInvalida("devolucion", "Datos de devolución incompletos."),
        51231 => new RecursoNoEncontrado("Entrega, unidad o devolución inexistente."),
        _ => new ConflictoSuministro("La unidad o devolución no admite esta operación.")
    };
}
