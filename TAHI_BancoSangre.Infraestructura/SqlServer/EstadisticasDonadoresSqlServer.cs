using System.Data;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion.Donadores;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class EstadisticasDonadoresSqlServer(string lectura) : IEstadisticasDonadores
{
    public async Task<EstadisticasDonadores> ConsultarAsync(
        DateTimeOffset desde, DateTimeOffset hasta, CancellationToken token)
    {
        const string sql = """
            WITH Actividad AS (
                SELECT DonorId, 0 AS Tipo FROM don.Donor WHERE CreatedAtUtc >= @desde AND CreatedAtUtc < @hasta
                UNION ALL
                SELECT DonorId, 1 FROM don.DonorEvaluation WHERE EvaluatedAtUtc >= @desde AND EvaluatedAtUtc < @hasta
                UNION ALL
                SELECT DonorId, 2 FROM don.Donation WHERE StartedAtUtc >= @desde AND StartedAtUtc < @hasta
            )
            SELECT COUNT_BIG(DISTINCT DonorId),
                COUNT_BIG(CASE WHEN Tipo = 1 THEN 1 END),
                COUNT_BIG(CASE WHEN Tipo = 2 THEN 1 END)
            FROM Actividad;
            """;

        await using var conexion = new SqlConnection(lectura);
        await using var comando = new SqlCommand(sql, conexion);
        comando.Parameters.Add("@desde", SqlDbType.DateTime2).Value = desde.UtcDateTime;
        comando.Parameters.Add("@hasta", SqlDbType.DateTime2).Value = hasta.UtcDateTime;
        await conexion.OpenAsync(token);
        await using var resultado = await comando.ExecuteReaderAsync(token);
        await resultado.ReadAsync(token);
        return new EstadisticasDonadores(resultado.GetInt64(0), resultado.GetInt64(1), resultado.GetInt64(2));
    }
}
