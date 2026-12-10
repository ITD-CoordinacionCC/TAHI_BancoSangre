using System.Data;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion.Inventario;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class DemandaInventarioSqlServer(string primaria) : IDemandaInventario
{
    public async Task<IReadOnlyList<DemandaComponente>> ConsultarAsync(DateTimeOffset desde, DateTimeOffset hasta, CancellationToken token)
    {
        // El periodo selecciona solicitudes recibidas: entregadas y pendientes son su estado actual.
        const string sql = """
            SELECT l.ComponentCode, SUM(CONVERT(bigint,l.RequestedQuantity)), SUM(e.Entregadas),
                SUM(CASE WHEN r.Status IN ('CANCELLED','REJECTED') THEN CONVERT(bigint,0)
                    WHEN l.RequestedQuantity > e.Entregadas THEN CONVERT(bigint,l.RequestedQuantity) - e.Entregadas
                    ELSE CONVERT(bigint,0) END)
            FROM req.HospitalRequest r JOIN req.HospitalRequestLine l ON l.HospitalRequestId = r.HospitalRequestId
            OUTER APPLY (SELECT COUNT_BIG(*) AS Entregadas FROM req.DeliveryUnit du
                JOIN req.Delivery d ON d.DeliveryId = du.DeliveryId
                WHERE du.HospitalRequestLineId = l.HospitalRequestLineId AND d.Status <> 'CANCELLED') e
            WHERE r.ReceivedAtUtc >= @desde AND r.ReceivedAtUtc < @hasta
            GROUP BY l.ComponentCode ORDER BY l.ComponentCode;
            """;
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        comando.Parameters.Add("@desde", SqlDbType.DateTime2).Value = desde.UtcDateTime;
        comando.Parameters.Add("@hasta", SqlDbType.DateTime2).Value = hasta.UtcDateTime;
        await conexion.OpenAsync(token);
        await using var lector = await comando.ExecuteReaderAsync(token);
        var filas = new List<DemandaComponente>();
        while (await lector.ReadAsync(token))
            filas.Add(new(lector.GetString(0), lector.GetInt64(1), lector.GetInt64(2), lector.GetInt64(3)));
        return filas;
    }
}
