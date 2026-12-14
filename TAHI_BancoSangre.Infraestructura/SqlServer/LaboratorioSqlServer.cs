using System.Data;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Donadores;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class LaboratorioSqlServer(string primaria, Guid operador) : ILaboratorio
{
    public async Task<bool> RegistrarMuestraAsync(MuestraDatos datos, CancellationToken token)
    {
        const string sql = """
            SET NOCOUNT ON;
            DECLARE @donacion bigint, @unidad bigint, @solicitud bigint;
            IF @origen = 0
                SELECT @donacion = DonationId FROM don.Donation WHERE DonationUid = @origenUid;
            IF @origen = 1
                SELECT @unidad = BloodUnitId FROM inv.BloodUnit WHERE UnitUid = @origenUid;
            IF @origen = 2
                SELECT @solicitud = HospitalRequestId FROM req.HospitalRequest WHERE RequestUid = @origenUid;
            IF @donacion IS NULL AND @unidad IS NULL AND @solicitud IS NULL
                THROW 51101, 'Origen de muestra inexistente.', 1;
            INSERT don.Sample (SampleUid, DonationId, BloodUnitId, HospitalRequestId, SampleTypeCode,
                CollectedAtUtc, Status)
            VALUES (@uid, @donacion, @unidad, @solicitud, @tipo, @fecha, 'COLLECTED');
            """;
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        comando.Parameters.Add("@uid", SqlDbType.UniqueIdentifier).Value = datos.Uid;
        comando.Parameters.Add("@origen", SqlDbType.Int).Value = (int)datos.Origen;
        comando.Parameters.Add("@origenUid", SqlDbType.UniqueIdentifier).Value = datos.OrigenUid;
        comando.Parameters.Add("@tipo", SqlDbType.VarChar, 40).Value = datos.Tipo;
        comando.Parameters.Add("@fecha", SqlDbType.DateTime2).Value = datos.Fecha.UtcDateTime;
        try
        {
            await conexion.OpenAsync(token);
            await comando.ExecuteNonQueryAsync(token);
            return true;
        }
        catch (SqlException error) when (error.Number is 2601 or 2627)
        {
            return false;
        }
        catch (SqlException error) when (error.Number == 51101)
        {
            throw new RecursoNoEncontrado("No existe la donación, unidad o solicitud indicada.");
        }
    }

    public async Task<ResultadoAnalisis> GuardarResultadoAsync(AnalisisDatos datos, CancellationToken token)
    {
        const string sql = """
            SET NOCOUNT ON;
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DECLARE @muestraId bigint, @estado varchar(20), @pruebaId smallint, @anterior bigint, @vigente uniqueidentifier;
            SELECT @muestraId = SampleId, @estado = Status FROM don.Sample WITH (UPDLOCK, HOLDLOCK)
                WHERE SampleUid = @muestra;
            IF @muestraId IS NULL
                THROW 51102, 'Muestra inexistente.', 1;
            IF @estado = 'REJECTED'
                THROW 51103, 'Muestra rechazada.', 1;
            SELECT @pruebaId = LaboratoryTestTypeId FROM cat.LaboratoryTestType WHERE TestCode = @prueba AND IsActive = 1;
            IF @pruebaId IS NULL
                THROW 51104, 'Prueba no habilitada.', 1;
            SELECT TOP (1) @anterior = LaboratoryResultId, @vigente = ResultUid FROM don.LaboratoryResult
                WHERE SampleId = @muestraId AND LaboratoryTestTypeId = @pruebaId
                ORDER BY LaboratoryResultId DESC;
            IF (@anterior IS NULL AND @sustituye IS NOT NULL)
                OR (@anterior IS NOT NULL AND (@sustituye IS NULL OR @vigente <> @sustituye))
                THROW 51105, 'Resultado previo incorrecto.', 1;
            DECLARE @nuevo table (Uid uniqueidentifier);
            INSERT don.LaboratoryResult (SampleId, LaboratoryTestTypeId, ResultCode, ResultValue, IsFinal,
                RecordedAtUtc, RecordedByUid, SupersedesResultId, CorrectionReason)
            OUTPUT inserted.ResultUid INTO @nuevo
            VALUES (@muestraId, @pruebaId, @resultado, @valor, @final, SYSUTCDATETIME(), @operador, @anterior, @motivo);
            UPDATE don.Sample SET Status = 'IN_ANALYSIS' WHERE SampleId = @muestraId AND Status = 'COLLECTED';
            COMMIT TRANSACTION;
            SELECT Uid FROM @nuevo;
            SELECT u.UnitUid FROM don.Sample s
            JOIN inv.BloodUnit u ON u.BloodUnitId = s.BloodUnitId OR u.DonationId = s.DonationId
            WHERE s.SampleId = @muestraId
            UNION
            SELECT u.UnitUid FROM don.Sample s
            JOIN req.Delivery d ON d.HospitalRequestId = s.HospitalRequestId AND d.Status <> 'CANCELLED'
            JOIN req.DeliveryUnit du ON du.DeliveryId = d.DeliveryId
            JOIN inv.BloodUnit u ON u.BloodUnitId = du.BloodUnitId
            WHERE s.SampleId = @muestraId
            ORDER BY UnitUid;
            """;
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        comando.Parameters.Add("@muestra", SqlDbType.UniqueIdentifier).Value = datos.MuestraUid;
        comando.Parameters.Add("@prueba", SqlDbType.VarChar, 40).Value = datos.Prueba;
        comando.Parameters.Add("@resultado", SqlDbType.VarChar, 40).Value = datos.Resultado;
        comando.Parameters.Add("@valor", SqlDbType.NVarChar, 200).Value = (object?)datos.Valor ?? DBNull.Value;
        comando.Parameters.Add("@final", SqlDbType.Bit).Value = datos.Final;
        comando.Parameters.Add("@sustituye", SqlDbType.UniqueIdentifier).Value = (object?)datos.SustituyeUid ?? DBNull.Value;
        comando.Parameters.Add("@motivo", SqlDbType.NVarChar, 500).Value = (object?)datos.Motivo ?? DBNull.Value;
        comando.Parameters.Add("@operador", SqlDbType.UniqueIdentifier).Value = operador;
        try
        {
            await conexion.OpenAsync(token);
            await using var lector = await comando.ExecuteReaderAsync(token);
            await lector.ReadAsync(token);
            var uid = lector.GetGuid(0);
            await lector.NextResultAsync(token);
            var unidades = new List<Guid>();
            while (await lector.ReadAsync(token))
            {
                unidades.Add(lector.GetGuid(0));
            }
            return new ResultadoAnalisis(uid, unidades.AsReadOnly());
        }
        catch (SqlException error) when (error.Number == 51102)
        {
            throw new RecursoNoEncontrado("No se encontró la muestra.");
        }
        catch (SqlException error) when (error.Number is >= 51103 and <= 51105)
        {
            throw new ConflictoSuministro(error.Number switch
            {
                51103 => "La muestra está rechazada.",
                51104 => "La prueba no está habilitada en el catálogo.",
                _ => "Indica el UID del resultado vigente de esta muestra y prueba."
            });
        }
    }
}
