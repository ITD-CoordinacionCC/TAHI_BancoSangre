using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Almacen;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class BorradoresRequisicionSqlServer(string primaria, Guid operador) : IBorradoresRequisicion, IConfirmacionesRequisicion
{
    public async Task<EnvioRequisicionPreparado> PrepararAsync(Guid borradorId, CancellationToken cancellationToken)
    {
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand("wh.PrepareWarehouseSend", conexion) { CommandType = CommandType.StoredProcedure };
        comando.Parameters.Add("@borrador", SqlDbType.UniqueIdentifier).Value = borradorId;
        comando.Parameters.Add("@actor", SqlDbType.UniqueIdentifier).Value = operador;
        try
        {
            await conexion.OpenAsync(cancellationToken);
            await using var lector = await comando.ExecuteReaderAsync(cancellationToken);
            if (!await lector.ReadAsync(cancellationToken)) throw new InvalidOperationException("No se obtuvo la requisición.");
            return new(LeerAcuse(lector, 3, 4), lector.GetString(2));
        }
        catch (SqlException error) when (error.Number is 51330 or 51331 or 51332) { throw Traducir(error.Number); }
    }

    public async Task<AcuseRequisicion> RegistrarResultadoAsync(Guid borradorId, ResultadoEnvioRequisicion resultado,
        CancellationToken cancellationToken)
    {
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand("wh.RecordWarehouseSendResult", conexion) { CommandType = CommandType.StoredProcedure };
        comando.Parameters.Add("@borrador", SqlDbType.UniqueIdentifier).Value = borradorId;
        comando.Parameters.Add("@estado", SqlDbType.VarChar, 24).Value = resultado.Estado switch
        {
            EstadoEnvioRequisicion.Registrada => "REGISTERED",
            EstadoEnvioRequisicion.RequiereRevision => "REQUIRES_REVIEW",
            EstadoEnvioRequisicion.PendienteConfirmacion => "PENDING_CONFIRMATION",
            _ => throw new ArgumentOutOfRangeException(nameof(resultado))
        };
        comando.Parameters.Add("@almacenUid", SqlDbType.UniqueIdentifier).Value = (object?)resultado.Id ?? DBNull.Value;
        comando.Parameters.Add("@folio", SqlDbType.NVarChar, 60).Value = (object?)resultado.Folio ?? DBNull.Value;
        comando.Parameters.Add("@http", SqlDbType.Int).Value = (object?)resultado.CodigoHttp ?? DBNull.Value;
        comando.Parameters.Add("@actor", SqlDbType.UniqueIdentifier).Value = operador;
        try
        {
            await conexion.OpenAsync(cancellationToken);
            await using var lector = await comando.ExecuteReaderAsync(cancellationToken);
            if (!await lector.ReadAsync(cancellationToken)) throw new InvalidOperationException("No se obtuvo el acuse.");
            return LeerAcuse(lector, 2, 3);
        }
        catch (SqlException error) when (error.Number is 51330 or 51331 or 51332) { throw Traducir(error.Number); }
    }

    public async Task<Guid> GuardarAsync(BorradorRequisicionValidado borrador, CancellationToken cancellationToken)
    {
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand("wh.SaveWarehouseDraft", conexion) { CommandType = CommandType.StoredProcedure };
        comando.Parameters.Add("@borrador", SqlDbType.UniqueIdentifier).Value = borrador.BorradorId;
        comando.Parameters.Add("@area", SqlDbType.UniqueIdentifier).Value = borrador.AreaSolicitanteId;
        comando.Parameters.Add("@prioridad", SqlDbType.VarChar, 12).Value = borrador.Prioridad;
        comando.Parameters.Add("@peticion", SqlDbType.NVarChar, -1).Value = borrador.PeticionJson;
        comando.Parameters.Add("@partidas", SqlDbType.NVarChar, -1).Value =
            JsonSerializer.Serialize(borrador.Partidas, JsonSerializerOptions.Web);
        comando.Parameters.Add("@actor", SqlDbType.UniqueIdentifier).Value = operador;
        try
        {
            await conexion.OpenAsync(cancellationToken);
            return (Guid)(await comando.ExecuteScalarAsync(cancellationToken))!;
        }
        catch (SqlException error) when (error.Number == 51330)
        {
            throw new EntradaInvalida("borrador", "Los datos de la requisición no son válidos.");
        }
        catch (SqlException error) when (error.Number == 51331)
        {
            throw new ConflictoSuministro("Una requisición confirmada no se puede modificar.");
        }
    }

    private static AcuseRequisicion LeerAcuse(SqlDataReader lector, int indiceId, int indiceFolio) => new(
        lector.GetGuid(0), lector.GetString(1) switch
        {
            "PENDING_CONFIRMATION" => EstadoRequisicion.PendienteConfirmacion,
            "REGISTERED" => EstadoRequisicion.Registrada,
            "REQUIRES_REVIEW" => EstadoRequisicion.RequiereRevision,
            _ => throw new InvalidOperationException("Estado de requisición desconocido.")
        }, lector.IsDBNull(indiceId) ? null : lector.GetGuid(indiceId),
        lector.IsDBNull(indiceFolio) ? null : lector.GetString(indiceFolio));

    private static Exception Traducir(int numero) => numero switch
    {
        51330 => new EntradaInvalida("borrador", "Los datos de la requisición no son válidos."),
        51332 => new RecursoNoEncontrado("No existe el borrador de requisición."),
        _ => new ConflictoSuministro("La requisición o el acuse no admite esta operación.")
    };
}
