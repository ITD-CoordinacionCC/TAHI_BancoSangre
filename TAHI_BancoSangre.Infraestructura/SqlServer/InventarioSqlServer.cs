using System.Data;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Inventario;
using TAHI_BancoSangre.Dominio.Inventario;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class InventarioSqlServer(string primaria, Guid operador) : IInventarioLectura, IIngresoUnidadPersistente
{
    public async Task<IReadOnlyList<UnidadInventario>> ConsultarAsync(string? componente, EstadoUnidad? estado,
        CancellationToken token)
    {
        const string sql = """
            SELECT u.UnitUid, u.ComponentCode, vigencia.Estado, l.LocationCode, u.ExpiresAtUtc, u.ABOGroup, u.RhD
            FROM inv.BloodUnit u
            LEFT JOIN inv.StorageLocation l ON l.StorageLocationId = u.CurrentLocationId
            CROSS APPLY (SELECT CASE
                WHEN u.Status = 'DELIVERED' THEN 'Entregada'
                WHEN u.Status IN ('DISCARDED','EXPIRED') OR u.ExpiresAtUtc <= SYSUTCDATETIME() THEN NULL
                WHEN EXISTS (SELECT 1 FROM inv.UnitBlock b WHERE b.BloodUnitId = u.BloodUnitId
                    AND b.ReleasedAtUtc IS NULL) THEN 'Bloqueada'
                WHEN EXISTS (SELECT 1 FROM req.UnitReservation r WHERE r.BloodUnitId = u.BloodUnitId
                    AND r.Status = 'ACTIVE') THEN 'Reservada'
                WHEN EXISTS (SELECT 1 FROM inv.vw_EligibleBloodUnit v WHERE v.BloodUnitId = u.BloodUnitId)
                    THEN 'Disponible'
                ELSE 'PendienteLiberacion' END AS Estado) vigencia
            WHERE vigencia.Estado IS NOT NULL
                AND (@componente IS NULL OR u.ComponentCode = @componente)
                AND (@estado IS NULL OR vigencia.Estado = @estado)
            ORDER BY u.ExpiresAtUtc, u.UnitUid;
            """;
        if (componente is { Length: > 40 })
            throw new EntradaInvalida("componente", "Indica el código de un componente del catálogo.");
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        comando.Parameters.Add("@componente", SqlDbType.VarChar, 40).Value = (object?)componente ?? DBNull.Value;
        comando.Parameters.Add("@estado", SqlDbType.VarChar, 24).Value = (object?)estado?.ToString() ?? DBNull.Value;
        await conexion.OpenAsync(token);
        await using var datos = await comando.ExecuteReaderAsync(token);
        var unidades = new List<UnidadInventario>();
        while (await datos.ReadAsync(token))
        {
            unidades.Add(new UnidadInventario(datos.GetGuid(0), datos.GetString(1), Enum.Parse<EstadoUnidad>(datos.GetString(2)),
                datos.IsDBNull(3) ? null : datos.GetString(3), DateTime.SpecifyKind(datos.GetDateTime(4), DateTimeKind.Utc),
                datos.IsDBNull(5) ? null : datos.GetString(5),
                datos.IsDBNull(6) ? null : datos.GetString(6) == "POS" ? "POSITIVO" : "NEGATIVO"));
        }
        return unidades.AsReadOnly();
    }

    public async Task<UnidadInventario> RegistrarAsync(DatosIngresoUnidad datos, CancellationToken token)
    {
        const string sql = """
            SET NOCOUNT ON;
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DECLARE @donacionId bigint, @extraida datetime2(3), @ubicacionId int, @codigo varchar(40),
                @politicaId int, @ahora datetime2(3) = SYSUTCDATETIME();
            SELECT @donacionId = DonationId, @extraida = StartedAtUtc FROM don.Donation
            WHERE DonationUid = @donacion AND Outcome = 'COMPLETED';
            SELECT @ubicacionId = StorageLocationId, @codigo = LocationCode FROM inv.StorageLocation
            WHERE LocationUid = @ubicacion AND IsActive = 1;
            SELECT @politicaId = p.PreservationPolicyId FROM cat.PreservationPolicy p
            JOIN cat.ComponentType c ON c.ComponentCode = p.ComponentCode AND c.IsActive = 1
            WHERE p.ComponentCode = @componente AND p.ProductVariantCode = @variante AND p.PolicyVersion = @politica
                AND p.EffectiveFromUtc <= @ahora AND (p.EffectiveToUtc IS NULL OR p.EffectiveToUtc > @ahora);
            IF @donacionId IS NULL OR @ubicacionId IS NULL OR @politicaId IS NULL OR @caducidad <= @ahora
                THROW 51210, 'Referencias de ingreso inválidas.', 1;
            DECLARE @nueva table (Id bigint);
            INSERT inv.BloodUnit (UnitUid, DonationId, UnitNumber, ComponentCode, ProductVariantCode, PreservationPolicyId,
                CollectedAtUtc, ExpiresAtUtc, Status, CurrentLocationId, CreatedByUid)
            OUTPUT inserted.BloodUnitId INTO @nueva
            VALUES (@uid, @donacionId, @numero, @componente, @variante, @politicaId, @extraida,
                @caducidad, 'PENDING_TESTS', @ubicacionId, @operador);
            INSERT inv.UnitMovement (BloodUnitId, ToLocationId, MovementType, MovedAtUtc, PerformedByUid)
            SELECT Id, @ubicacionId, 'RECEIVED', @ahora, @operador FROM @nueva;
            COMMIT TRANSACTION;
            SELECT @codigo;
            """;
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        comando.Parameters.Add("@uid", SqlDbType.UniqueIdentifier).Value = datos.Uid;
        comando.Parameters.Add("@donacion", SqlDbType.UniqueIdentifier).Value = datos.DonacionUid;
        comando.Parameters.Add("@numero", SqlDbType.VarChar, 60).Value = datos.Numero;
        comando.Parameters.Add("@componente", SqlDbType.VarChar, 40).Value = datos.Componente;
        comando.Parameters.Add("@variante", SqlDbType.VarChar, 60).Value = datos.Variante;
        comando.Parameters.Add("@politica", SqlDbType.VarChar, 30).Value = datos.VersionPolitica;
        comando.Parameters.Add("@ubicacion", SqlDbType.UniqueIdentifier).Value = datos.UbicacionUid;
        comando.Parameters.Add("@caducidad", SqlDbType.DateTime2).Value = datos.Caducidad.UtcDateTime;
        comando.Parameters.Add("@operador", SqlDbType.UniqueIdentifier).Value = operador;
        try
        {
            await conexion.OpenAsync(token);
            var ubicacion = (string)(await comando.ExecuteScalarAsync(token))!;
            return new UnidadInventario(datos.Uid, datos.Componente, EstadoUnidad.PendienteLiberacion, ubicacion, datos.Caducidad);
        }
        catch (SqlException error) when (error.Number is 2601 or 2627 or 51210)
        {
            throw new ConflictoSuministro(error.Number == 51210
                ? "El ingreso requiere donación completa, ubicación y política vigentes y caducidad futura."
                : "El UID o número de unidad ya existe.");
        }
    }
}
