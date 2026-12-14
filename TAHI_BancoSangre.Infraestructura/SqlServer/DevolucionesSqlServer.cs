using System.Data;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class DevolucionesSqlServer(string primaria, Guid operador) : IDevoluciones
{
    public async Task<Registro<Guid>> SolicitarAsync(string modulo, Guid entrega, Guid unidad, Guid origen, string motivo, CancellationToken token)
    {
        await using var conexion = new SqlConnection(primaria);
        await using var cmd = new SqlCommand("req.RequestUnitReturn", conexion) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.Add("@modulo", SqlDbType.VarChar, 20).Value = modulo switch
        {
            "urgencias" => "URGENCIAS", "quirofano" => "QUIROFANO", "piso-hospitalario" => "PISO_HOSPITALARIO",
            _ => throw new EntradaInvalida("modulo", "El módulo no está habilitado.")
        };
        cmd.Parameters.Add("@entrega", SqlDbType.UniqueIdentifier).Value = entrega;
        cmd.Parameters.Add("@unidad", SqlDbType.UniqueIdentifier).Value = unidad;
        cmd.Parameters.Add("@origen", SqlDbType.UniqueIdentifier).Value = origen;
        cmd.Parameters.Add("@motivo", SqlDbType.NVarChar, 500).Value = motivo;
        try
        {
            await conexion.OpenAsync(token);
            await using var lector = await cmd.ExecuteReaderAsync(token);
            await lector.ReadAsync(token);
            return new Registro<Guid>((EstadoRegistro)lector.GetInt32(1), lector.GetGuid(0));
        }
        catch (SqlException error) when (error.Number is 51230 or 51231 or 51232) { throw Traducir(error.Number); }
    }

    public async Task<bool> RecibirAsync(Guid devolucion, Guid operacion, string condicion, CancellationToken token)
    {
        await using var conexion = new SqlConnection(primaria);
        await using var cmd = new SqlCommand("req.ReceiveUnitReturn", conexion) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.Add("@devolucion", SqlDbType.UniqueIdentifier).Value = devolucion;
        cmd.Parameters.Add("@operacion", SqlDbType.UniqueIdentifier).Value = operacion;
        cmd.Parameters.Add("@condicion", SqlDbType.NVarChar, 500).Value = condicion;
        cmd.Parameters.Add("@operador", SqlDbType.UniqueIdentifier).Value = operador;
        try
        {
            await conexion.OpenAsync(token);
            return (int)(await cmd.ExecuteScalarAsync(token))! == 0;
        }
        catch (SqlException error) when (error.Number is 51230 or 51231 or 51232) { throw Traducir(error.Number); }
    }

    public async Task<Registro<DetalleDevolucion>> ResolverAsync(Guid devolucion, Guid operacion, string disposicion,
        string motivo, string? evidencia, string? protocolo, CancellationToken token)
    {
        await using var conexion = new SqlConnection(primaria);
        await using var cmd = new SqlCommand(protocolo is null ? "req.ResolveUnitReturnDemo" : "req.ResolveUnitReturn", conexion) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.Add("@uid", SqlDbType.UniqueIdentifier).Value = devolucion;
        cmd.Parameters.Add("@operacion", SqlDbType.UniqueIdentifier).Value = operacion;
        cmd.Parameters.Add("@operador", SqlDbType.UniqueIdentifier).Value = operador;
        cmd.Parameters.Add("@decision", SqlDbType.VarChar, 24).Value = disposicion;
        cmd.Parameters.Add("@motivo", SqlDbType.NVarChar, 500).Value = motivo;
        cmd.Parameters.Add("@evidencia", SqlDbType.NVarChar, 500).Value = (object?)evidencia ?? DBNull.Value;
        if (protocolo is not null) cmd.Parameters.Add("@protocolo", SqlDbType.VarChar, 40).Value = protocolo;
        int codigo;
        try
        {
            await conexion.OpenAsync(token);
            codigo = (int)(await cmd.ExecuteScalarAsync(token))!;
        }
        catch (SqlException error) when (error.Number is 51230 or 51231 or 51232) { throw Traducir(error.Number); }

        var detalle = await ConsultarAsync(devolucion, token) ?? throw new InvalidOperationException("No se guardó la resolución.");
        return new Registro<DetalleDevolucion>(codigo == 0 ? EstadoRegistro.Creado : EstadoRegistro.Existente, detalle);
    }

    public async Task<DetalleDevolucion?> ConsultarAsync(Guid devolucion, CancellationToken token)
    {
        const string sql = """
            SELECT d.DeliveryUid, u.UnitUid, r.Status, r.Reason, r.RequestedAtUtc,
                r.ReceivedAtUtc, r.ReceivedByUid, r.ObservedCondition, r.ResolvedAtUtc, r.ResolvedByUid, r.ResolutionCode,
                r.ResolutionReason, r.ResolutionEvidence
            FROM req.ReturnRequest r
            JOIN req.DeliveryUnit du ON du.DeliveryUnitId = r.DeliveryUnitId
            JOIN req.Delivery d ON d.DeliveryId = du.DeliveryId
            JOIN inv.BloodUnit u ON u.BloodUnitId = du.BloodUnitId
            WHERE r.ReturnRequestUid = @devolucion;
            """;
        await using var conexion = new SqlConnection(primaria);
        await using var cmd = new SqlCommand(sql, conexion);
        cmd.Parameters.Add("@devolucion", SqlDbType.UniqueIdentifier).Value = devolucion;
        await conexion.OpenAsync(token);
        await using var lector = await cmd.ExecuteReaderAsync(token);
        if (!await lector.ReadAsync(token))
            return null;

        var estado = lector.GetString(2) switch
        {
            "REQUESTED" => "solicitada",
            "RECEIVED_FOR_REVIEW" => "recibida_en_revision",
            "ACCEPTED" => "aceptada",
            "REJECTED" => "rechazada",
            "DISPOSED" => "baja",
            _ => throw new InvalidOperationException("Estado de devolución desconocido.")
        };
        return new DetalleDevolucion(devolucion, $"ENT-{lector.GetGuid(0):N}", lector.GetGuid(1), estado,
            lector.GetString(3), Utc(lector.GetDateTime(4)), lector.IsDBNull(5) ? null : Utc(lector.GetDateTime(5)),
            lector.IsDBNull(6) ? null : lector.GetGuid(6), lector.IsDBNull(7) ? null : lector.GetString(7),
            lector.IsDBNull(8) ? null : Utc(lector.GetDateTime(8)), lector.IsDBNull(9) ? null : lector.GetGuid(9),
            lector.IsDBNull(10) ? null : lector.GetString(10), lector.IsDBNull(11) ? null : lector.GetString(11),
            lector.IsDBNull(12) ? null : lector.GetString(12));
    }

    private static DateTime Utc(DateTime valor) => DateTime.SpecifyKind(valor, DateTimeKind.Utc);

    private static Exception Traducir(int numero) => numero switch
    {
        51230 => new EntradaInvalida("devolucion", "Datos de devolución incompletos."),
        51231 => new RecursoNoEncontrado("Entrega, unidad o devolución inexistente."),
        _ => new ConflictoSuministro("La unidad o devolución no admite esta operación.")
    };
}
