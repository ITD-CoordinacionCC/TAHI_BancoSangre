using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class HemovigilanciaSqlServer(string primaria, Guid operador) : IHemovigilancia
{
    private const string VincularUnidades = """
        DECLARE @relaciones table (UnitUid uniqueidentifier PRIMARY KEY, BloodUnitId bigint NOT NULL);
        INSERT @relaciones
        SELECT u.UnitUid, u.BloodUnitId FROM OPENJSON(@unidades) j
        JOIN inv.BloodUnit u ON u.UnitUid = TRY_CONVERT(uniqueidentifier, j.value)
        WHERE EXISTS (
            SELECT 1 FROM req.DeliveryUnit du
            JOIN req.Delivery d ON d.DeliveryId = du.DeliveryId
            JOIN req.HospitalRequest r ON r.HospitalRequestId = d.HospitalRequestId
            WHERE du.BloodUnitId = u.BloodUnitId AND d.Status <> 'CANCELLED'
                AND r.SourceModuleCode = @modulo
                AND (@entregaId IS NULL OR d.DeliveryId = @entregaId)
                AND (@solicitudId IS NULL OR r.HospitalRequestId = @solicitudId)
                AND (@paciente IS NULL OR r.PatientUid = @paciente)
        );
        IF (SELECT COUNT(*) FROM @relaciones) <> (SELECT COUNT(*) FROM OPENJSON(@unidades))
            THROW 51112, 'Una unidad no corresponde al expediente indicado.', 1;
        INSERT req.HemovigilanceReportUnit (HemovigilanceReportId, BloodUnitId)
        SELECT @reporteId, r.BloodUnitId FROM @relaciones r
        WHERE NOT EXISTS (SELECT 1 FROM req.HemovigilanceReportUnit x
            WHERE x.HemovigilanceReportId = @reporteId AND x.BloodUnitId = r.BloodUnitId);
        """;

    private const string BloquearReporte = """
        DECLARE @reporteId bigint, @estado varchar(20), @modulo varchar(20),
            @solicitudId bigint, @entregaId bigint, @paciente uniqueidentifier;
        SELECT @reporteId = HemovigilanceReportId, @estado = Status, @modulo = SourceModuleCode,
            @solicitudId = HospitalRequestId, @entregaId = DeliveryId, @paciente = PatientUid
        FROM req.HemovigilanceReport WITH (UPDLOCK, HOLDLOCK) WHERE ReportUid = @reporte;
        IF @reporteId IS NULL
            THROW 51110, 'Reporte inexistente.', 1;
        IF @estado = 'CLOSED'
            THROW 51113, 'Reporte cerrado.', 1;
        """;

    public async Task<Registro<Guid>> ReportarAsync(ReporteAdverso datos, CancellationToken token)
    {
        const string sql = """
            SET NOCOUNT ON;
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DECLARE @reporteId bigint, @uid uniqueidentifier, @anterior binary(32), @solicitudId bigint, @entregaId bigint;
            SELECT @reporteId = HemovigilanceReportId, @uid = ReportUid, @anterior = PayloadHash
            FROM req.HemovigilanceReport WITH (UPDLOCK, HOLDLOCK)
            WHERE SourceModuleCode = @modulo AND SourceReportUid = @origen;
            IF @reporteId IS NOT NULL
            BEGIN
                COMMIT TRANSACTION;
                SELECT @uid, CASE WHEN @anterior = @hash THEN 1 ELSE 2 END;
                RETURN;
            END;
            IF @entrega IS NOT NULL
            BEGIN
                SELECT @entregaId=d.DeliveryId, @solicitudId=r.HospitalRequestId,
                    @paciente=COALESCE(@paciente,r.PatientUid)
                FROM req.Delivery d
                JOIN req.HospitalRequest r ON r.HospitalRequestId=d.HospitalRequestId
                WHERE d.DeliveryUid=@entrega AND d.Status<>'CANCELLED' AND r.SourceModuleCode=@modulo
                    AND (@solicitud IS NULL OR r.RequestUid=@solicitud)
                    AND (@paciente IS NULL OR r.PatientUid=@paciente);
                IF @entregaId IS NULL
                    THROW 51111, 'Entrega ajena, inexistente o con referencias incompatibles.', 1;
            END
            ELSE IF @solicitud IS NOT NULL
            BEGIN
                SELECT @solicitudId = HospitalRequestId, @paciente = COALESCE(@paciente, PatientUid)
                FROM req.HospitalRequest
                WHERE RequestUid = @solicitud AND SourceModuleCode = @modulo
                    AND (@paciente IS NULL OR PatientUid = @paciente);
                IF @solicitudId IS NULL
                    THROW 51111, 'Solicitud ajena o inexistente.', 1;
            END;
            DECLARE @nuevo table (Id bigint, Uid uniqueidentifier);
            INSERT req.HemovigilanceReport (SourceModuleCode, SourceReportUid, HospitalRequestId, PatientUid,
                EventTypeCode, Description, Status, ReportedAtUtc, PayloadHash, DeliveryId, ReportedByUid)
            OUTPUT inserted.HemovigilanceReportId, inserted.ReportUid INTO @nuevo
            VALUES (@modulo, @origen, @solicitudId, @paciente, @tipo, @descripcion, 'OPEN', SYSUTCDATETIME(), @hash,
                @entregaId, @operador);
            SELECT @reporteId = Id, @uid = Uid FROM @nuevo;
            """ + "\n" + VincularUnidades + "\n" + """
            COMMIT TRANSACTION;
            SELECT @uid, 0;
            """;
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        Uid(comando, "@origen", datos.OrigenUid);
        Uid(comando, "@solicitud", datos.SolicitudUid);
        Uid(comando, "@paciente", datos.PacienteUid);
        Uid(comando, "@entrega", datos.EntregaUid);
        Uid(comando, "@operador", operador);
        comando.Parameters.Add("@modulo", SqlDbType.VarChar, 20).Value = datos.Modulo;
        comando.Parameters.Add("@tipo", SqlDbType.VarChar, 40).Value = datos.Tipo;
        Texto(comando, "@descripcion", datos.Descripcion);
        Unidades(comando, datos.Unidades);
        comando.Parameters.Add("@hash", SqlDbType.Binary, 32).Value = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(datos));
        try
        {
            await conexion.OpenAsync(token);
            await using var lector = await comando.ExecuteReaderAsync(token);
            await lector.ReadAsync(token);
            return new Registro<Guid>((EstadoRegistro)lector.GetInt32(1), lector.GetGuid(0));
        }
        catch (SqlException error) when (EsErrorDeNegocio(error))
        {
            throw Traducir(error.Number);
        }
    }

    public async Task<Guid> SeguirAsync(SeguimientoAdverso datos, CancellationToken token)
    {
        const string sql = "SET NOCOUNT ON; SET XACT_ABORT ON; BEGIN TRANSACTION;\n" + BloquearReporte
            + "\n" + VincularUnidades + "\n" + """
            DECLARE @nuevo table (Uid uniqueidentifier);
            INSERT req.HemovigilanceFollowUp (HemovigilanceReportId, Findings, ActionsTaken, Pending, RecordedByUid)
            OUTPUT inserted.FollowUpUid INTO @nuevo
            VALUES (@reporteId, @hallazgos, @acciones, @pendiente, @operador);
            UPDATE req.HemovigilanceReport SET Status = CASE WHEN @pendiente = 1 THEN 'INVESTIGATING' ELSE 'RESOLVED' END
            WHERE HemovigilanceReportId = @reporteId;
            COMMIT TRANSACTION;
            SELECT Uid FROM @nuevo;
            """;
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        Uid(comando, "@reporte", datos.ReporteUid);
        Uid(comando, "@operador", operador);
        Texto(comando, "@hallazgos", datos.Hallazgos);
        Texto(comando, "@acciones", datos.Acciones);
        Unidades(comando, datos.Unidades);
        comando.Parameters.Add("@pendiente", SqlDbType.Bit).Value = datos.Pendiente;
        try
        {
            await conexion.OpenAsync(token);
            return (Guid)(await comando.ExecuteScalarAsync(token))!;
        }
        catch (SqlException error) when (EsErrorDeNegocio(error))
        {
            throw Traducir(error.Number);
        }
    }

    public async Task CerrarAsync(Guid reporte, string resolucion, CancellationToken token)
    {
        const string sql = "SET NOCOUNT ON; SET XACT_ABORT ON; BEGIN TRANSACTION;\n" + BloquearReporte + "\n" + """
            IF @estado <> 'RESOLVED'
                THROW 51114, 'Seguimiento pendiente.', 1;
            UPDATE req.HemovigilanceReport
            SET Status = 'CLOSED', ClosedAtUtc = SYSUTCDATETIME(), ClosedByUid = @operador, Resolution = @resolucion
            WHERE HemovigilanceReportId = @reporteId;
            COMMIT TRANSACTION;
            """;
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        Uid(comando, "@reporte", reporte);
        Uid(comando, "@operador", operador);
        Texto(comando, "@resolucion", resolucion);
        try
        {
            await conexion.OpenAsync(token);
            await comando.ExecuteNonQueryAsync(token);
        }
        catch (SqlException error) when (EsErrorDeNegocio(error))
        {
            throw Traducir(error.Number);
        }
    }

    private static void Uid(SqlCommand comando, string nombre, Guid? valor) =>
        comando.Parameters.Add(nombre, SqlDbType.UniqueIdentifier).Value = (object?)valor ?? DBNull.Value;

    private static void Texto(SqlCommand comando, string nombre, string valor) =>
        comando.Parameters.Add(nombre, SqlDbType.NVarChar, 2000).Value = valor;

    private static void Unidades(SqlCommand comando, Guid[] unidades) =>
        comando.Parameters.Add("@unidades", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(unidades);

    private static bool EsErrorDeNegocio(SqlException error) => error.Number is >= 51110 and <= 51114;

    private static Exception Traducir(int codigo) => codigo switch
    {
        51110 => new RecursoNoEncontrado("No se encontró el reporte."),
        51111 => new RecursoNoEncontrado("No se encontró una entrega o solicitud del módulo que coincida con las referencias."),
        51112 => new ConflictoSuministro("Una unidad indicada no corresponde a las entregas del reporte."),
        51113 => new ConflictoSuministro("El reporte ya está cerrado."),
        _ => new ConflictoSuministro("Completa el seguimiento antes de cerrar el reporte.")
    };
}
