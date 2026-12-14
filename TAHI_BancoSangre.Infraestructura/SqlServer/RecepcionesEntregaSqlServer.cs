using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class RecepcionesEntregaSqlServer(string primaria, Guid operador)
    : IRecepcionesEntrega, IRecepcionPorEntrega
{
    public Task<RecepcionRegistrada> RegistrarAsync(RecepcionEntrega datos, CancellationToken token) =>
        EjecutarAsync("req.RecordDeliveryReceipt", datos.Modulo, datos.EntregaUid, datos.OperacionUid, cmd =>
        {
            cmd.Parameters.Add("@unidad", SqlDbType.UniqueIdentifier).Value = datos.UnidadUid;
            cmd.Parameters.Add("@resultado", SqlDbType.VarChar, 24).Value = datos.Resultado;
            cmd.Parameters.Add("@notas", SqlDbType.NVarChar, 500).Value = (object?)datos.Notas ?? DBNull.Value;
        }, token);

    public Task<RecepcionRegistrada> RegistrarAsync(RecepcionPorEntrega datos, CancellationToken token) =>
        EjecutarAsync("req.RecordDeliveryReceiptBatch", datos.Modulo, datos.EntregaUid, datos.OperacionUid, cmd =>
        {
            cmd.Parameters.Add("@unidades", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(datos.Unidades);
            cmd.Parameters.Add("@observacion", SqlDbType.NVarChar, 500).Value = (object?)datos.Observacion ?? DBNull.Value;
            cmd.Parameters.Add("@hash", SqlDbType.Binary, 32).Value = SHA256.HashData(
                JsonSerializer.SerializeToUtf8Bytes(new { datos.Unidades, datos.Observacion }));
        }, token);

    private async Task<RecepcionRegistrada> EjecutarAsync(string procedimiento, string moduloSolicitante, Guid entrega,
        Guid operacion, Action<SqlCommand> vincular, CancellationToken token)
    {
        var modulo = moduloSolicitante switch
        {
            "urgencias" => "URGENCIAS",
            "quirofano" => "QUIROFANO",
            "piso-hospitalario" => "PISO_HOSPITALARIO",
            _ => throw new EntradaInvalida("modulo", "El módulo no está habilitado.")
        };
        await using var conexion = new SqlConnection(primaria);
        await using var cmd = new SqlCommand(procedimiento, conexion)
        {
            CommandType = CommandType.StoredProcedure
        };
        cmd.Parameters.Add("@modulo", SqlDbType.VarChar, 20).Value = modulo;
        cmd.Parameters.Add("@entrega", SqlDbType.UniqueIdentifier).Value = entrega;
        cmd.Parameters.Add("@origen", SqlDbType.UniqueIdentifier).Value = operacion;
        cmd.Parameters.Add("@actor", SqlDbType.UniqueIdentifier).Value = operador;
        vincular(cmd);
        try
        {
            await conexion.OpenAsync(token);
            await using var lector = await cmd.ExecuteReaderAsync(CommandBehavior.SingleRow, token);
            if (!await lector.ReadAsync(token))
                throw new InvalidOperationException("SQL Server no devolvió el acuse de recepción.");
            return new RecepcionRegistrada(lector.GetGuid(0), lector.GetBoolean(1));
        }
        catch (SqlException error) when (error.Number is 51250 or 51251 or 51252)
        {
            throw error.Number switch
            {
                51250 => new EntradaInvalida("recepcion", "Datos de recepción inválidos."),
                51251 => new RecursoNoEncontrado("Entrega o unidad inexistente para el módulo."),
                _ => new ConflictoSuministro("La recepción ya existe o la entrega está cerrada.")
            };
        }
    }
}
