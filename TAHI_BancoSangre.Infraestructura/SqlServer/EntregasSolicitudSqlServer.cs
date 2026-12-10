using System.Data;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class EntregasSolicitudSqlServer(string primaria) : IEntregasSolicitud
{
    public async Task<IReadOnlyList<EntregaSuministro>?> ConsultarAsync(string modulo, Guid solicitud, CancellationToken token)
    {
        const string sql = """
            SELECT HospitalRequestId FROM req.HospitalRequest WHERE RequestUid=@solicitud AND SourceModuleCode=@modulo;
            SELECT e.DeliveryUid, u.UnitUid FROM req.Delivery e
            JOIN req.HospitalRequest r ON r.HospitalRequestId=e.HospitalRequestId
            JOIN req.DeliveryUnit du ON du.DeliveryId=e.DeliveryId
            JOIN inv.BloodUnit u ON u.BloodUnitId=du.BloodUnitId
            WHERE r.RequestUid=@solicitud AND r.SourceModuleCode=@modulo AND e.Status <> 'CANCELLED'
            ORDER BY e.DeliveredAtUtc, e.DeliveryId, du.DeliveryUnitId;
            """;
        var codigoModulo = modulo switch
        {
            "urgencias" => "URGENCIAS", "quirofano" => "QUIROFANO", "piso-hospitalario" => "PISO_HOSPITALARIO",
            _ => throw new EntradaInvalida("modulo", "El módulo no está habilitado.")
        };
        await using var conexion = new SqlConnection(primaria);
        await using var cmd = new SqlCommand(sql, conexion);
        cmd.Parameters.Add("@solicitud", SqlDbType.UniqueIdentifier).Value = solicitud;
        cmd.Parameters.Add("@modulo", SqlDbType.VarChar, 20).Value = codigoModulo;
        await conexion.OpenAsync(token);
        await using var lector = await cmd.ExecuteReaderAsync(token);
        if (!await lector.ReadAsync(token)) return null;
        await lector.NextResultAsync(token);
        var unidadesPorEntrega = new Dictionary<Guid, List<Guid>>();
        while (await lector.ReadAsync(token))
        {
            var entrega = lector.GetGuid(0);
            if (!unidadesPorEntrega.TryGetValue(entrega, out var unidades)) unidadesPorEntrega.Add(entrega, unidades = []);
            unidades.Add(lector.GetGuid(1));
        }
        return unidadesPorEntrega.Select(x => new EntregaSuministro($"ENT-{x.Key:N}", $"SOL-{solicitud:N}", x.Value)).ToArray();
    }
}
