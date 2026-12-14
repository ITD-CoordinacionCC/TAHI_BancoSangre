using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion.Solicitudes;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class ColaSolicitudesSqlServer(string primaria) : IColaSolicitudes
{
    public async Task<IReadOnlyList<SolicitudEnCola>> ConsultarAsync(CancellationToken token)
    {
        // Es una lista para revisión humana, no una reserva ni una decisión clínica automática.
        const string sql = """
            SELECT TOP (100) r.RequestUid, l.ComponentCode, r.Priority, r.ReceivedAtUtc,
                l.RequestedQuantity - entregas.Total AS Pendientes
            FROM req.HospitalRequest r
            JOIN req.HospitalRequestLine l ON l.HospitalRequestId = r.HospitalRequestId
            CROSS APPLY (
                SELECT COUNT(*) AS Total FROM req.DeliveryUnit u
                JOIN req.Delivery d ON d.DeliveryId = u.DeliveryId AND d.Status <> 'CANCELLED'
                WHERE u.HospitalRequestLineId = l.HospitalRequestLineId
            ) entregas
            WHERE r.Status IN ('RECEIVED', 'ACCEPTED', 'PARTIALLY_FULFILLED')
                AND entregas.Total < l.RequestedQuantity
            ORDER BY CASE r.Priority WHEN 'URGENTE' THEN 0 ELSE 1 END, r.ReceivedAtUtc, r.HospitalRequestId;
            """;
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        await conexion.OpenAsync(token);
        await using var lector = await comando.ExecuteReaderAsync(token);
        var resultado = new List<SolicitudEnCola>();
        while (await lector.ReadAsync(token))
        {
            var fechaUtc = DateTime.SpecifyKind(lector.GetDateTime(3), DateTimeKind.Utc);
            resultado.Add(new SolicitudEnCola($"SOL-{lector.GetGuid(0):N}", lector.GetString(1), lector.GetString(2),
                new DateTimeOffset(fechaUtc), lector.GetInt32(4)));
        }
        return resultado;
    }
}
