using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class DestinosEntregaSqlServer(string primaria, Guid operador) : IDestinosEntrega
{
    public async Task<Registro<Guid>> RegistrarTransfusionAsync(string modulo, Guid entrega, Guid unidad, Guid origen,
        DateTimeOffset informadoEn, CancellationToken token)
    {
        await using var conexion = new SqlConnection(primaria);
        await using var cmd = new SqlCommand("req.ReportUnitTransfusion", conexion) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.Add("@modulo", SqlDbType.VarChar, 20).Value = modulo switch
        {
            "urgencias" => "URGENCIAS", "quirofano" => "QUIROFANO", "piso-hospitalario" => "PISO_HOSPITALARIO",
            _ => throw new EntradaInvalida("modulo", "El módulo no está habilitado.")
        };
        cmd.Parameters.Add("@entrega", SqlDbType.UniqueIdentifier).Value = entrega;
        cmd.Parameters.Add("@unidad", SqlDbType.UniqueIdentifier).Value = unidad;
        cmd.Parameters.Add("@origen", SqlDbType.UniqueIdentifier).Value = origen;
        cmd.Parameters.Add("@actor", SqlDbType.UniqueIdentifier).Value = operador;
        cmd.Parameters.Add("@informado", SqlDbType.DateTime2).Value = informadoEn.UtcDateTime;
        cmd.Parameters.Add("@hash", SqlDbType.Binary, 32).Value = SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(new { entrega, unidad, informadoEn }));
        try
        {
            await conexion.OpenAsync(token);
            await using var lector = await cmd.ExecuteReaderAsync(token);
            await lector.ReadAsync(token);
            return new Registro<Guid>((EstadoRegistro)lector.GetInt32(1), lector.GetGuid(0));
        }
        catch (SqlException error) when (error.Number is 51240 or 51241 or 51242 or 51243)
        {
            throw error.Number switch
            {
                51240 => new EntradaInvalida("destino", "Datos de destino incompletos."),
                51241 => new RecursoNoEncontrado("Entrega o unidad inexistente."),
                51243 => new EntradaInvalida("informadoEn", "Indica una fecha entre el despacho de la unidad y la hora actual."),
                _ => new ConflictoSuministro("La unidad ya tiene un destino incompatible.")
            };
        }
    }
}
