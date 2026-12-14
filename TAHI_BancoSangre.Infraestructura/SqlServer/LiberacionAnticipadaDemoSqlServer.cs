using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class LiberacionAnticipadaDemoSqlServer(string primaria, Guid medico, Guid operador, string? protocolo = null) : ILiberacionAnticipadaDemo
{
    public Task<Registro<DetalleLiberacionAnticipada>> SolicitarAsync(Guid uid, Guid solicitud, string motivo,
        IReadOnlyList<Guid> unidades, CancellationToken token) =>
        EjecutarAsync(uid, protocolo is null ? "req.RequestEarlyReleaseDemo" : "req.RequestEarlyRelease", parametros =>
        {
            parametros.Add("@solicitud", SqlDbType.UniqueIdentifier).Value = solicitud;
            parametros.Add("@medico", SqlDbType.UniqueIdentifier).Value = medico;
            parametros.Add("@motivo", SqlDbType.NVarChar, 500).Value = motivo;
            parametros.Add("@unidades", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(unidades);
        }, token);

    public Task<Registro<DetalleLiberacionAnticipada>> AutorizarAsync(Guid uid, CancellationToken token) =>
        EjecutarAsync(uid, protocolo is null ? "req.IssueEarlyReleaseDemo" : "req.IssueEarlyRelease",
            parametros => parametros.Add("@operador", SqlDbType.UniqueIdentifier).Value = operador, token);

    private async Task<Registro<DetalleLiberacionAnticipada>> EjecutarAsync(Guid uid, string procedimiento,
        Action<SqlParameterCollection> configurar, CancellationToken token)
    {
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(procedimiento, conexion) { CommandType = CommandType.StoredProcedure };
        comando.Parameters.Add("@uid", SqlDbType.UniqueIdentifier).Value = uid;
        configurar(comando.Parameters);
        if (protocolo is not null) comando.Parameters.Add("@protocolo", SqlDbType.VarChar, 40).Value = protocolo;
        int codigo;
        try
        {
            await conexion.OpenAsync(token);
            codigo = (int)(await comando.ExecuteScalarAsync(token))!;
        }
        catch (SqlException error) when (error.Number is 51261 or 51262)
        {
            throw error.Number == 51261
                ? new RecursoNoEncontrado(error.Message)
                : new ConflictoSuministro(error.Message);
        }

        var detalle = await ConsultarAsync(uid, token) ?? throw new InvalidOperationException("No se guardó la liberación de demostración.");
        return new Registro<DetalleLiberacionAnticipada>(codigo == 0 ? EstadoRegistro.Creado : EstadoRegistro.Existente, detalle);
    }

    public async Task<DetalleLiberacionAnticipada?> ConsultarAsync(Guid uid, CancellationToken token)
    {
        const string sql = """
            SELECT h.RequestUid, r.Reason, r.RequestedByUid, r.RequestedAtUtc, r.UnitsJson,
                d.DeliveryUid, e.BloodBankAuthorizerUid, e.AuthorizedAtUtc, e.ProtocolVersion,
                CASE
                    WHEN d.DeliveryUid IS NOT NULL THEN 'despachada'
                    WHEN h.Status = 'CANCELLED' THEN 'cancelada'
                    WHEN h.Status IN ('REJECTED', 'FULFILLED') THEN 'cerrada_sin_despacho'
                    WHEN h.Status = 'CORRECTION_REQUIRED' THEN 'requiere_correccion'
                    ELSE 'pendiente_autorizacion'
                END AS Estado,
                COALESCE((SELECT u.UnitUid FROM req.EmergencyReleaseUnit eu
                 JOIN inv.BloodUnit u ON u.BloodUnitId = eu.BloodUnitId
                 WHERE eu.EmergencyReleaseId = e.EmergencyReleaseId AND eu.CompatibilityPending = 1
                 ORDER BY u.UnitUid FOR JSON PATH), N'[]') AS Pendientes
            FROM req.EarlyReleaseRequest r
            JOIN req.HospitalRequest h ON h.HospitalRequestId = r.HospitalRequestId
            LEFT JOIN req.Delivery d ON d.DeliveryId = r.DeliveryId
            LEFT JOIN req.EmergencyRelease e ON e.EmergencyReleaseId = r.EmergencyReleaseId
            WHERE r.RequestUid = @uid AND ((@protocolo IS NULL AND r.RequestProtocolVersion IS NULL)
                OR (@protocolo IS NOT NULL AND r.RequestProtocolVersion IS NOT NULL));
            """;
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        comando.Parameters.Add("@uid", SqlDbType.UniqueIdentifier).Value = uid;
        comando.Parameters.Add("@protocolo", SqlDbType.VarChar, 40).Value = (object?)protocolo ?? DBNull.Value;
        await conexion.OpenAsync(token);
        await using var lector = await comando.ExecuteReaderAsync(token);
        if (!await lector.ReadAsync(token))
            return null;
        var folioEntrega = lector.IsDBNull(5) ? null : $"ENT-{lector.GetGuid(5):N}";
        using var pendientes = JsonDocument.Parse(lector.GetString(10));
        return new DetalleLiberacionAnticipada(uid, $"SOL-{lector.GetGuid(0):N}",
            lector.GetString(9),
            lector.GetString(1), lector.GetGuid(2), DateTime.SpecifyKind(lector.GetDateTime(3), DateTimeKind.Utc),
            JsonSerializer.Deserialize<Guid[]>(lector.GetString(4))!,
            folioEntrega, lector.IsDBNull(6) ? null : lector.GetGuid(6),
            lector.IsDBNull(7) ? null : DateTime.SpecifyKind(lector.GetDateTime(7), DateTimeKind.Utc),
            lector.IsDBNull(8) ? null : lector.GetString(8),
            pendientes.RootElement.EnumerateArray().Select(unidad => unidad.GetProperty("UnitUid").GetGuid()).ToArray());
    }
}
