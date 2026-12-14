using System.Data;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion.Donadores;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class ProcesoDonadorSqlServer(string primaria, Guid operador) : IProcesoDonador
{
    public async Task<Guid?> EvaluarAsync(EvaluacionDonador datos, CancellationToken token)
    {
        const string sql = """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;

            DECLARE @donadorId bigint;
            SELECT @donadorId = DonorId FROM don.Donor WITH (UPDLOCK, HOLDLOCK)
            WHERE DonorUid = @donador AND IsActive = 1;

            DECLARE @nuevo table (Uid uniqueidentifier);
            IF @donadorId IS NOT NULL
                INSERT don.DonorEvaluation (DonorId, EvaluatedAtUtc, Decision, DecisionReason, EvaluatorUid)
                OUTPUT inserted.EvaluationUid INTO @nuevo (Uid)
                VALUES (@donadorId, @fecha, @decision, @motivo, @operador);

            COMMIT TRANSACTION;
            SELECT Uid FROM @nuevo;
            """;

        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        VincularActorYDonador(comando, datos.DonadorUid);
        comando.Parameters.Add("@fecha", SqlDbType.DateTime2).Value = datos.Fecha.UtcDateTime;
        comando.Parameters.Add("@decision", SqlDbType.VarChar, 20).Value = datos.Decision;
        AgregarTexto(comando, "@motivo", datos.Motivo);
        await conexion.OpenAsync(token);
        return await comando.ExecuteScalarAsync(token) as Guid?;
    }

    public async Task<Guid?> RegistrarExtraccionAsync(ExtraccionDonador datos, CancellationToken token)
    {
        const string sql = """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;

            DECLARE @donadorId bigint;
            SELECT @donadorId = DonorId FROM don.Donor WITH (UPDLOCK, HOLDLOCK)
            WHERE DonorUid = @donador AND IsActive = 1;

            DECLARE @evaluacionId bigint, @uidVigente uniqueidentifier, @decision varchar(20), @evaluada datetime2(3);
            SELECT TOP (1) @evaluacionId = DonorEvaluationId, @uidVigente = EvaluationUid,
                @decision = Decision, @evaluada = EvaluatedAtUtc
            FROM don.DonorEvaluation WHERE DonorId = @donadorId
            ORDER BY EvaluatedAtUtc DESC, DonorEvaluationId DESC;

            DECLARE @nuevo table (Uid uniqueidentifier);
            IF @uidVigente = @evaluacion AND @decision = 'ELIGIBLE'
                AND @inicio >= @evaluada
                AND NOT EXISTS (SELECT 1 FROM don.Donation WHERE DonorEvaluationId = @evaluacionId)
                INSERT don.Donation (DonorId, DonorEvaluationId, StartedAtUtc, CompletedAtUtc, Outcome,
                    Notes, CollectionDisposition, RecordedByUid)
                OUTPUT inserted.DonationUid INTO @nuevo (Uid)
                VALUES (@donadorId, @evaluacionId, @inicio, @fin, @resultado, @incidencia, @destino, @operador);

            COMMIT TRANSACTION;
            SELECT Uid FROM @nuevo;
            """;

        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        VincularActorYDonador(comando, datos.DonadorUid);
        comando.Parameters.Add("@evaluacion", SqlDbType.UniqueIdentifier).Value = datos.EvaluacionUid;
        comando.Parameters.Add("@resultado", SqlDbType.VarChar, 20).Value = datos.Resultado;
        comando.Parameters.Add("@inicio", SqlDbType.DateTime2).Value = datos.Inicio.UtcDateTime;
        comando.Parameters.Add("@fin", SqlDbType.DateTime2).Value = datos.Fin.UtcDateTime;
        AgregarTexto(comando, "@incidencia", datos.Incidencia);
        AgregarTexto(comando, "@destino", datos.Destino);
        await conexion.OpenAsync(token);
        return await comando.ExecuteScalarAsync(token) as Guid?;
    }

    private void VincularActorYDonador(SqlCommand comando, Guid donador)
    {
        comando.Parameters.Add("@donador", SqlDbType.UniqueIdentifier).Value = donador;
        comando.Parameters.Add("@operador", SqlDbType.UniqueIdentifier).Value = operador;
    }

    private static void AgregarTexto(SqlCommand comando, string nombre, string? valor) =>
        comando.Parameters.Add(nombre, SqlDbType.NVarChar, 500).Value = (object?)valor ?? DBNull.Value;
}
