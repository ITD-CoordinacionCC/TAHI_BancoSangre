using System.Data;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Inventario;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class ProcesamientoSqlServer(string primaria, Guid operador) : IProcesamiento
{
    private const string BloquearUnidad = """
        DECLARE @id bigint, @estado varchar(24), @caduca datetime2(3), @grupo varchar(2),
            @ubicacionActual int, @politicaActual int, @donacion bigint, @extraccion datetime2(3), @version binary(8);
        DECLARE @ahora datetime2(3) = SYSUTCDATETIME();
        SELECT @id = BloodUnitId, @estado = Status, @caduca = ExpiresAtUtc, @ubicacionActual = CurrentLocationId,
            @politicaActual = PreservationPolicyId, @donacion = DonationId, @extraccion = CollectedAtUtc,
            @version = RowVersion, @grupo = CASE WHEN BloodGroupVerifiedAtUtc IS NOT NULL THEN ABOGroup END
        FROM inv.BloodUnit WITH (UPDLOCK, HOLDLOCK) WHERE UnitUid = @unidad;
        IF @id IS NULL
            THROW 51120, 'Unidad inexistente.', 1;
        """;

    private const string ValidarSinCompromisos = """
        IF EXISTS (SELECT 1 FROM inv.UnitBlock WHERE BloodUnitId = @id AND ReleasedAtUtc IS NULL)
            OR EXISTS (SELECT 1 FROM req.UnitReservation WHERE BloodUnitId = @id AND Status = 'ACTIVE')
            THROW 51122, 'Unidad bloqueada o reservada.', 1;
        """;

    public async Task<Guid> ProcesarAsync(ComponenteProcesado datos, CancellationToken token)
    {
        const string sql = "SET NOCOUNT ON; SET XACT_ABORT ON; BEGIN TRANSACTION;\n" + BloquearUnidad
            + "\n" + ValidarSinCompromisos + "\n" + """
            IF @estado <> 'PENDING_TESTS' OR @caduca <= @ahora OR @caducidad <= @ahora
                THROW 51121, 'Unidad de origen no procesable o caducidad inválida.', 1;
            DECLARE @politica int, @ubicacionId int;
            SELECT @politica = p.PreservationPolicyId FROM cat.PreservationPolicy p
            JOIN cat.ComponentType c ON c.ComponentCode = p.ComponentCode AND c.IsActive = 1
            WHERE p.ComponentCode = @componente AND p.ProductVariantCode = @variante AND p.PolicyVersion = @versionPolitica
                AND p.EffectiveFromUtc <= @ahora AND (p.EffectiveToUtc IS NULL OR p.EffectiveToUtc > @ahora);
            SELECT @ubicacionId = StorageLocationId FROM inv.StorageLocation WHERE LocationUid = @ubicacion AND IsActive = 1;
            IF @politica IS NULL OR @ubicacionId IS NULL
                THROW 51123, 'Política o ubicación no habilitada.', 1;
            DECLARE @nuevo table (Uid uniqueidentifier, Id bigint);
            INSERT inv.BloodUnit (DonationId, UnitNumber, ComponentCode, ProductVariantCode, PreservationPolicyId,
                CollectedAtUtc, ExpiresAtUtc, Status, CurrentLocationId, CreatedByUid, ParentBloodUnitId)
            OUTPUT inserted.UnitUid, inserted.BloodUnitId INTO @nuevo
            VALUES (@donacion, @numero, @componente, @variante, @politica, @extraccion,
                @caducidad, 'PENDING_TESTS', @ubicacionId, @operador, @id);
            INSERT inv.UnitMovement (BloodUnitId, ToLocationId, MovementType, MovedAtUtc, PerformedByUid, Reason)
            SELECT Id, @ubicacionId, 'RECEIVED', @ahora, @operador, N'Componente derivado' FROM @nuevo;
            COMMIT TRANSACTION;
            SELECT Uid FROM @nuevo;
            """;
        return (Guid)(await EjecutarAsync(sql, datos.OrigenUid, comando =>
        {
            comando.Parameters.Add("@numero", SqlDbType.VarChar, 60).Value = datos.Numero;
            comando.Parameters.Add("@componente", SqlDbType.VarChar, 40).Value = datos.Componente;
            comando.Parameters.Add("@variante", SqlDbType.VarChar, 60).Value = datos.Variante;
            comando.Parameters.Add("@versionPolitica", SqlDbType.VarChar, 30).Value = datos.VersionPolitica;
            comando.Parameters.Add("@ubicacion", SqlDbType.UniqueIdentifier).Value = datos.UbicacionUid;
            comando.Parameters.Add("@caducidad", SqlDbType.DateTime2).Value = datos.Caducidad.UtcDateTime;
        }, static (comando, ct) => comando.ExecuteScalarAsync(ct), token))!;
    }

    public async Task<IReadOnlyList<Guid>> BloquearAsync(Guid unidad, string codigo, string motivo, CancellationToken token)
    {
        const string sql = "SET NOCOUNT ON; SET XACT_ABORT ON; BEGIN TRANSACTION;\n" + BloquearUnidad + "\n" + """
            SET ANSI_NULLS ON;
            SET QUOTED_IDENTIFIER ON;
            SET ANSI_PADDING ON;
            SET ANSI_WARNINGS ON;
            SET ARITHABORT ON;
            SET CONCAT_NULL_YIELDS_NULL ON;
            SET NUMERIC_ROUNDABORT OFF;
            IF @estado NOT IN ('PENDING_TESTS','AVAILABLE') OR @caduca <= @ahora
                THROW 51121, 'Unidad fuera de inventario operativo.', 1;
            IF NOT EXISTS (SELECT 1 FROM inv.UnitBlock
                WHERE BloodUnitId = @id AND ReleasedAtUtc IS NULL AND ReasonCode = @codigo AND Reason = @motivo)
                INSERT inv.UnitBlock (BloodUnitId, ReasonCode, Reason, BlockedAtUtc, BlockedByUid)
                VALUES (@id, @codigo, @motivo, @ahora, @operador);
            DECLARE @afectadas table (Uid uniqueidentifier PRIMARY KEY);
            INSERT @afectadas SELECT DISTINCT r.RequestUid FROM req.UnitReservation u
            JOIN req.HospitalRequestLine l ON l.HospitalRequestLineId = u.HospitalRequestLineId
            JOIN req.HospitalRequest r ON r.HospitalRequestId = l.HospitalRequestId
            WHERE u.BloodUnitId = @id AND u.Status = 'ACTIVE';
            COMMIT TRANSACTION;
            SELECT Uid FROM @afectadas ORDER BY Uid;
            """;
        return await EjecutarAsync<IReadOnlyList<Guid>>(sql, unidad, comando =>
        {
            comando.Parameters.Add("@codigo", SqlDbType.VarChar, 40).Value = codigo;
            comando.Parameters.Add("@motivo", SqlDbType.NVarChar, 500).Value = motivo;
        }, async (comando, ct) =>
        {
            var solicitudes = new List<Guid>();
            await using var lector = await comando.ExecuteReaderAsync(ct);
            while (await lector.ReadAsync(ct))
            {
                solicitudes.Add(lector.GetGuid(0));
            }
            return solicitudes.AsReadOnly();
        }, token);
    }

    public Task LiberarAsync(Guid unidad, Guid revision, CancellationToken token)
    {
        const string sql = "SET NOCOUNT ON; SET XACT_ABORT ON; BEGIN TRANSACTION;\n" + BloquearUnidad
            + "\n" + ValidarSinCompromisos + "\n" + """
            IF @estado <> 'PENDING_TESTS' OR @caduca <= @ahora OR @grupo IS NULL
                THROW 51121, 'La unidad no cumple el estado, la caducidad o la verificación de grupo.', 1;
            IF NOT EXISTS (SELECT 1 FROM inv.StorageLocation WHERE StorageLocationId = @ubicacionActual AND IsActive = 1)
                OR NOT EXISTS (SELECT 1 FROM cat.PreservationPolicy p
                    JOIN cat.ComponentType c ON c.ComponentCode = p.ComponentCode AND c.IsActive = 1
                    WHERE p.PreservationPolicyId = @politicaActual AND p.EffectiveFromUtc <= @ahora
                    AND (p.EffectiveToUtc IS NULL OR p.EffectiveToUtc > @ahora))
                THROW 51123, 'Política o ubicación no habilitada.', 1;
            IF NOT EXISTS (SELECT 1 FROM inv.UnitReleaseReview
                WHERE ReviewUid = @revision AND BloodUnitId = @id AND ApprovedUnitVersion = @version
                    AND ApprovedAtUtc <= @ahora AND ValidUntilUtc > @ahora)
                THROW 51124, 'Falta una revisión clínica vigente para esta versión de la unidad.', 1;
            IF EXISTS (SELECT 1 FROM inv.UnitBlock b
                JOIN inv.UnitReleaseReview r ON r.ReviewUid = @revision
                WHERE b.BloodUnitId = @id AND b.BlockedAtUtc >= r.ApprovedAtUtc)
                THROW 51124, 'Un bloqueo posterior requiere una nueva revisión.', 1;
            IF EXISTS (SELECT 1 FROM don.Sample s
                JOIN don.LaboratoryResult l ON l.SampleId = s.SampleId
                JOIN inv.UnitReleaseReview r ON r.ReviewUid = @revision
                WHERE (s.BloodUnitId = @id OR s.DonationId = @donacion) AND l.RecordedAtUtc >= r.ApprovedAtUtc)
                THROW 51124, 'Un resultado posterior requiere una nueva revisión.', 1;
            UPDATE inv.BloodUnit SET Status = 'AVAILABLE'
            WHERE BloodUnitId = @id;
            INSERT inv.UnitMovement (BloodUnitId, FromLocationId, ToLocationId, MovementType,
                MovedAtUtc, PerformedByUid, Reason)
            VALUES (@id, @ubicacionActual, @ubicacionActual, 'RELEASED', @ahora, @operador, CONVERT(nvarchar(36), @revision));
            COMMIT TRANSACTION;
            """;
        return EjecutarAsync(sql, unidad, comando =>
            comando.Parameters.Add("@revision", SqlDbType.UniqueIdentifier).Value = revision,
            static (comando, ct) => comando.ExecuteNonQueryAsync(ct), token);
    }

    private async Task<T> EjecutarAsync<T>(string sql, Guid unidad, Action<SqlCommand> parametros,
        Func<SqlCommand, CancellationToken, Task<T>> ejecutar, CancellationToken token)
    {
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        comando.Parameters.Add("@unidad", SqlDbType.UniqueIdentifier).Value = unidad;
        comando.Parameters.Add("@operador", SqlDbType.UniqueIdentifier).Value = operador;
        parametros(comando);
        try
        {
            await conexion.OpenAsync(token);
            return await ejecutar(comando, token);
        }
        catch (SqlException error) when (error.Number == 51120)
        {
            throw new RecursoNoEncontrado("No se encontró la unidad.");
        }
        catch (SqlException error) when (error.Number is >= 51121 and <= 51124 or 2601 or 2627)
        {
            throw new ConflictoSuministro(error.Number switch
            {
                51121 => "El estado, la caducidad o la verificación de grupo impiden esta operación.",
                51122 => "La unidad tiene un bloqueo o una reserva activa.",
                51123 => "La política de conservación o la ubicación no están habilitadas.",
                51124 => "Se requiere una revisión clínica vigente para esta versión de la unidad.",
                _ => "El número de unidad ya existe."
            });
        }
    }
}
