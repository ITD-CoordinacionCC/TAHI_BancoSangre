using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Inventario;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class IncidenciasConservacionSqlServer(string primaria, Guid operador) : IIncidenciasConservacion
{
    public async Task<DetalleIncidenciaConservacion?> ConsultarAsync(Guid uid, CancellationToken token)
    {
        const string sql = """
            SELECT i.IncidentUid, e.EquipmentUid, i.IncidentType, i.Description, i.StartedAtUtc, i.RecordedByUid
            FROM inv.ConservationIncident i JOIN inv.RefrigerationEquipment e ON e.EquipmentId=i.EquipmentId
            WHERE i.IncidentUid=@uid;
            SELECT u.UnitUid, iu.AssessmentStatus, CONVERT(bit, CASE WHEN EXISTS
                (SELECT 1 FROM inv.UnitBlock b WHERE b.BloodUnitId=iu.BloodUnitId AND b.ReleasedAtUtc IS NULL)
                THEN 1 ELSE 0 END)
            FROM inv.ConservationIncident i JOIN inv.ConservationIncidentUnit iu ON iu.ConservationIncidentId=i.ConservationIncidentId
                JOIN inv.BloodUnit u ON u.BloodUnitId=iu.BloodUnitId WHERE i.IncidentUid=@uid ORDER BY u.UnitUid;
            SELECT o.OperationUid, o.BackupStatus, o.EquipmentRecovered, o.Notes, o.RecordedAtUtc, o.RecordedByUid
            FROM inv.ConservationIncident i JOIN inv.PowerContingencyObservation o ON o.ConservationIncidentId=i.ConservationIncidentId
            WHERE i.IncidentUid=@uid ORDER BY o.RecordedAtUtc, o.ObservationId;
            """;
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        comando.Parameters.Add("@uid", SqlDbType.UniqueIdentifier).Value = uid;
        await conexion.OpenAsync(token);
        await using var lector = await comando.ExecuteReaderAsync(token);
        if (!await lector.ReadAsync(token)) return null;
        var incidencia = lector.GetGuid(0);
        var equipo = lector.GetGuid(1);
        var tipo = lector.GetString(2);
        var descripcion = lector.GetString(3);
        var inicio = DateTime.SpecifyKind(lector.GetDateTime(4), DateTimeKind.Utc);
        var responsable = lector.GetGuid(5);
        var unidades = new List<UnidadIncidencia>();
        await lector.NextResultAsync(token);
        while (await lector.ReadAsync(token)) unidades.Add(new(lector.GetGuid(0), lector.GetString(1), lector.GetBoolean(2)));
        var observaciones = new List<RegistroContingencia>();
        await lector.NextResultAsync(token);
        while (await lector.ReadAsync(token)) observaciones.Add(new(lector.GetGuid(0), lector.GetString(1), lector.GetBoolean(2),
            lector.GetString(3), DateTime.SpecifyKind(lector.GetDateTime(4), DateTimeKind.Utc), lector.GetGuid(5)));
        return new(incidencia, equipo, tipo, descripcion, inicio, responsable, unidades, observaciones);
    }

    public async Task RegistrarObservacionAsync(ObservacionContingencia datos, CancellationToken token)
    {
        const string sql = """
            SET NOCOUNT ON; SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DECLARE @id bigint, @previa bigint, @ahora datetime2(3) = SYSUTCDATETIME();
            SELECT @id = ConservationIncidentId FROM inv.ConservationIncident WITH (UPDLOCK, HOLDLOCK)
                WHERE IncidentUid = @incidencia AND IncidentType = 'POWER_FAILURE';
            IF @id IS NULL THROW 51310, 'Contingencia eléctrica inexistente.', 1;
            SELECT @previa = ObservationId FROM inv.PowerContingencyObservation WITH (UPDLOCK, HOLDLOCK)
                WHERE OperationUid = @operacion;
            IF @previa IS NOT NULL
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM inv.PowerContingencyObservation WHERE ObservationId = @previa
                    AND ConservationIncidentId = @id AND BackupStatus = @estado
                    AND EquipmentRecovered = @recuperado AND Notes COLLATE Latin1_General_100_BIN2 = @notas COLLATE Latin1_General_100_BIN2)
                    THROW 51311, 'UID reutilizado con otros datos.', 1;
                COMMIT TRANSACTION; RETURN;
            END;
            INSERT inv.PowerContingencyObservation (OperationUid, ConservationIncidentId, BackupStatus,
                EquipmentRecovered, Notes, RecordedAtUtc, RecordedByUid)
                VALUES (@operacion, @id, @estado, @recuperado, @notas, @ahora, @operador);
            INSERT audit.AuditEvent (ActorUid, ActionCode, EntityType, EntityUid, OccurredAtUtc, OutcomeCode)
                VALUES (@operador, 'POWER_CONTINGENCY_OBSERVED', 'ConservationIncident', @incidencia, @ahora, 'RECORDED');
            COMMIT TRANSACTION;
            """;
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        comando.Parameters.Add("@incidencia", SqlDbType.UniqueIdentifier).Value = datos.IncidenciaUid;
        comando.Parameters.Add("@operacion", SqlDbType.UniqueIdentifier).Value = datos.OperacionUid;
        comando.Parameters.Add("@estado", SqlDbType.VarChar, 20).Value = datos.EstadoRespaldo;
        comando.Parameters.Add("@recuperado", SqlDbType.Bit).Value = datos.EquipoRecuperado;
        comando.Parameters.Add("@notas", SqlDbType.NVarChar, 500).Value = datos.Notas;
        comando.Parameters.Add("@operador", SqlDbType.UniqueIdentifier).Value = operador;
        try { await conexion.OpenAsync(token); await comando.ExecuteNonQueryAsync(token); }
        catch (SqlException error) when (error.Number == 51310) { throw new RecursoNoEncontrado("No se encontró la contingencia eléctrica."); }
        catch (SqlException error) when (error.Number is 51311 or 2601 or 2627)
        { throw new ConflictoSuministro("El identificador de observación ya se usó con otros datos."); }
    }

    public async Task RegistrarAsync(IncidenciaConservacion datos, CancellationToken token)
    {
        const string sql = """
            SET NOCOUNT ON; SET XACT_ABORT ON;
            SET ANSI_NULLS ON; SET QUOTED_IDENTIFIER ON; SET ANSI_PADDING ON;
            SET ANSI_WARNINGS ON; SET ARITHABORT ON; SET CONCAT_NULL_YIELDS_NULL ON; SET NUMERIC_ROUNDABORT OFF;
            DECLARE @ahora datetime2(3) = SYSUTCDATETIME(), @equipoId int, @ubicacion int, @incidenciaId bigint;
            DECLARE @pedidas table (Uid uniqueidentifier PRIMARY KEY);
            INSERT @pedidas SELECT CONVERT(uniqueidentifier, [value]) FROM OPENJSON(@unidades);
            BEGIN TRANSACTION;
            SELECT @equipoId = EquipmentId, @ubicacion = StorageLocationId FROM inv.RefrigerationEquipment WITH (UPDLOCK, HOLDLOCK)
                WHERE EquipmentUid = @equipo AND IsActive = 1;
            IF @equipoId IS NULL THROW 51300, 'Equipo inexistente o inactivo.', 1;
            SELECT @incidenciaId = ConservationIncidentId FROM inv.ConservationIncident WITH (UPDLOCK, HOLDLOCK)
                WHERE IncidentUid = @uid;
            IF @incidenciaId IS NOT NULL
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM inv.ConservationIncident WHERE ConservationIncidentId = @incidenciaId
                    AND EquipmentId = @equipoId AND IncidentType = @tipo AND Description COLLATE Latin1_General_100_BIN2 = @descripcion COLLATE Latin1_General_100_BIN2)
                    OR EXISTS (SELECT Uid FROM @pedidas EXCEPT SELECT u.UnitUid FROM inv.ConservationIncidentUnit i
                        JOIN inv.BloodUnit u ON u.BloodUnitId = i.BloodUnitId WHERE i.ConservationIncidentId = @incidenciaId)
                    OR EXISTS (SELECT u.UnitUid FROM inv.ConservationIncidentUnit i JOIN inv.BloodUnit u ON u.BloodUnitId = i.BloodUnitId
                        WHERE i.ConservationIncidentId = @incidenciaId EXCEPT SELECT Uid FROM @pedidas)
                    THROW 51301, 'UID reutilizado con otros datos.', 1;
                COMMIT TRANSACTION; RETURN;
            END;
            DECLARE @afectadas table (Id bigint PRIMARY KEY, Uid uniqueidentifier);
            INSERT @afectadas SELECT u.BloodUnitId, u.UnitUid FROM inv.BloodUnit u WITH (UPDLOCK, HOLDLOCK)
                JOIN @pedidas p ON p.Uid = u.UnitUid
                WHERE u.Status IN ('PENDING_TESTS', 'AVAILABLE') AND u.CurrentLocationId = @ubicacion;
            IF @ubicacion IS NULL OR (SELECT COUNT(*) FROM @pedidas) <> (SELECT COUNT(*) FROM @afectadas)
                THROW 51302, 'Una unidad no pertenece a la ubicación del equipo o no está en inventario.', 1;
            INSERT inv.ConservationIncident (IncidentUid, EquipmentId, IncidentType, StartedAtUtc, Description, RecordedByUid)
                VALUES (@uid, @equipoId, @tipo, @ahora, @descripcion, @operador);
            SET @incidenciaId = SCOPE_IDENTITY();
            INSERT inv.ConservationIncidentUnit (ConservationIncidentId, BloodUnitId, AssessmentStatus)
                SELECT @incidenciaId, Id, 'PENDING' FROM @afectadas;
            INSERT inv.UnitBlock (BloodUnitId, ConservationIncidentId, ReasonCode, Reason, BlockedAtUtc, BlockedByUid)
                SELECT Id, @incidenciaId, 'CONSERVATION_INCIDENT', @descripcion, @ahora, @operador FROM @afectadas;
            INSERT audit.AuditEvent (ActorUid, ActionCode, EntityType, EntityUid, OccurredAtUtc, OutcomeCode)
                VALUES (@operador, 'CONSERVATION_INCIDENT', 'ConservationIncident', @uid, @ahora, 'RECORDED');
            COMMIT TRANSACTION;
            """;
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        comando.Parameters.Add("@uid", SqlDbType.UniqueIdentifier).Value = datos.Uid;
        comando.Parameters.Add("@equipo", SqlDbType.UniqueIdentifier).Value = datos.EquipoUid;
        comando.Parameters.Add("@tipo", SqlDbType.VarChar, 30).Value = datos.Tipo;
        comando.Parameters.Add("@descripcion", SqlDbType.NVarChar, 500).Value = datos.Descripcion;
        comando.Parameters.Add("@operador", SqlDbType.UniqueIdentifier).Value = operador;
        comando.Parameters.Add("@unidades", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(datos.Unidades);
        try
        {
            await conexion.OpenAsync(token);
            await comando.ExecuteNonQueryAsync(token);
        }
        catch (SqlException error) when (error.Number == 51300)
        {
            throw new RecursoNoEncontrado("No se encontró el equipo activo.");
        }
        catch (SqlException error) when (error.Number is 51301 or 51302 or 2601 or 2627)
        {
            throw new ConflictoSuministro("La incidencia no coincide con el registro existente o con las unidades del equipo.");
        }
    }
}
