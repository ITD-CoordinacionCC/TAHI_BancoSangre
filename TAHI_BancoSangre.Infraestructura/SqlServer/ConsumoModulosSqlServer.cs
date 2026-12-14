using System.Data;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class ConsumoModulosSqlServer(string primaria) : IConsumoModulos
{
    public async Task<IReadOnlyList<ConsumoModulo>> ConsultarAsync(DateTimeOffset desde, DateTimeOffset hasta, CancellationToken token)
    {
        const string sql = """
            WITH Eventos AS (
                SELECT r.SourceModuleCode AS Modulo, du.DeliveryUnitId AS Unidad, 'E' AS Tipo
                FROM req.DeliveryUnit du JOIN req.Delivery d ON d.DeliveryId=du.DeliveryId
                JOIN req.HospitalRequest r ON r.HospitalRequestId=d.HospitalRequestId
                WHERE d.Status <> 'CANCELLED' AND d.DeliveredAtUtc >= @desde AND d.DeliveredAtUtc < @hasta
                UNION ALL
                SELECT r.SourceModuleCode, du.DeliveryUnitId, 'R'
                FROM req.ReturnRequest ret JOIN req.DeliveryUnit du ON du.DeliveryUnitId=ret.DeliveryUnitId
                JOIN req.Delivery d ON d.DeliveryId=du.DeliveryId JOIN req.HospitalRequest r ON r.HospitalRequestId=d.HospitalRequestId
                WHERE ret.ReceivedAtUtc >= @desde AND ret.ReceivedAtUtc < @hasta
                UNION ALL
                SELECT r.SourceModuleCode, du.DeliveryUnitId, 'T'
                FROM req.UnitOutcome o JOIN req.DeliveryUnit du ON du.DeliveryUnitId=o.DeliveryUnitId
                JOIN req.Delivery d ON d.DeliveryId=du.DeliveryId JOIN req.HospitalRequest r ON r.HospitalRequestId=d.HospitalRequestId
                WHERE o.OutcomeCode='TRANSFUSED' AND o.ReportedAtUtc >= @desde AND o.ReportedAtUtc < @hasta
            )
            SELECT Modulo, COUNT_BIG(DISTINCT CASE WHEN Tipo='E' THEN Unidad END),
                COUNT_BIG(DISTINCT CASE WHEN Tipo='R' THEN Unidad END),
                COUNT_BIG(DISTINCT CASE WHEN Tipo='T' THEN Unidad END)
            FROM Eventos GROUP BY Modulo ORDER BY Modulo;
            """;
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        comando.Parameters.Add("@desde", SqlDbType.DateTime2).Value = desde.UtcDateTime;
        comando.Parameters.Add("@hasta", SqlDbType.DateTime2).Value = hasta.UtcDateTime;
        await conexion.OpenAsync(token);
        await using var lector = await comando.ExecuteReaderAsync(token);
        var filas = new List<ConsumoModulo>();
        while (await lector.ReadAsync(token))
            filas.Add(new ConsumoModulo(lector.GetString(0), lector.GetInt64(1), lector.GetInt64(2), lector.GetInt64(3)));
        return filas;
    }
}
