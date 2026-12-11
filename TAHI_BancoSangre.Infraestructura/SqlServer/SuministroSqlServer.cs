using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Solicitudes;
using TAHI_BancoSangre.Aplicacion.Suministro;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class SuministroSqlServer(string primaria, Guid operador, TimeProvider reloj, string? protocoloCruce = null)
    : ISolicitudes, ISuministro, ICancelacionSolicitud
{
    public async Task<EstadoSolicitud> CancelarAsync(string modulo, string folio, Guid uidOrigen, string motivo, CancellationToken token)
    {
        await using var conexion = new SqlConnection(primaria);
        await using var comando = Procedimiento(conexion, "req.CancelSupplyRequest");
        Agregar(comando, "@modulo", SqlDbType.VarChar, Modulo(modulo), 20);
        Agregar(comando, "@solicitud", SqlDbType.UniqueIdentifier, LeerFolio(folio, "SOL"));
        Agregar(comando, "@origen", SqlDbType.UniqueIdentifier, uidOrigen);
        Agregar(comando, "@motivo", SqlDbType.NVarChar, motivo, 500);
        try
        {
            await conexion.OpenAsync(token);
            await using var lector = await comando.ExecuteReaderAsync(token);
            await lector.ReadAsync(token);
            return LeerEstado(lector);
        }
        catch (SqlException error) when (error.Number is 51201 or 51203) { throw Traducir(error); }
    }

    public Task<Registro<EstadoSolicitud>> RegistrarAsync(string modulo, DatosSolicitud datos, CancellationToken token) =>
        RegistrarAsync(modulo, datos.UidSolicitudOrigen, datos.UidPaciente, datos.UidTriage, datos.Componente,
            datos.Cantidad, datos.Prioridad, null, token);

    public Task<Registro<EstadoSolicitud>> RegistrarAdicionalAsync(string modulo, string folioOriginal,
        DatosAdicional datos, CancellationToken token) => RegistrarAsync(modulo, datos.UidSolicitudOrigen,
            null, null, datos.Componente, datos.Cantidad, datos.Prioridad, LeerFolio(folioOriginal, "SOL"), token);

    private async Task<Registro<EstadoSolicitud>> RegistrarAsync(string modulo, Guid origen, Guid? paciente,
        Guid? triage, string componente, int cantidad, string prioridad, Guid? parent, CancellationToken token)
    {
        ValidarComponente(componente);
        await using var conexion = new SqlConnection(primaria);
        await using var comando = Procedimiento(conexion, "req.RegisterSupplyRequest");
        Agregar(comando, "@modulo", SqlDbType.VarChar, Modulo(modulo), 20);
        Agregar(comando, "@origen", SqlDbType.UniqueIdentifier, origen);
        Agregar(comando, "@paciente", SqlDbType.UniqueIdentifier, paciente);
        Agregar(comando, "@triage", SqlDbType.UniqueIdentifier, triage);
        Agregar(comando, "@parent", SqlDbType.UniqueIdentifier, parent);
        Agregar(comando, "@componente", SqlDbType.VarChar, componente, 40);
        Agregar(comando, "@cantidad", SqlDbType.Int, cantidad);
        Agregar(comando, "@prioridad", SqlDbType.VarChar, prioridad, 12);
        Agregar(comando, "@hash", SqlDbType.Binary,
            SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { paciente, triage, componente, cantidad, prioridad, parent })), 32);
        try
        {
            await conexion.OpenAsync(token);
            await using var lector = await comando.ExecuteReaderAsync(token);
            await lector.ReadAsync(token);
            return new Registro<EstadoSolicitud>((EstadoRegistro)lector.GetInt32(0), LeerEstado(lector));
        }
        catch (SqlException error) when (error.Number is 51201 or 51202)
        {
            throw Traducir(error);
        }
    }

    public async Task<EstadoSolicitud?> ConsultarAsync(string modulo, string folio, CancellationToken token)
    {
        if (!IntentarLeerFolio(folio, "SOL", out var uid))
            return null;
        const string sql = """
            SELECT b.*, e.DeliveryUid, u.UnitUid,
                CASE WHEN historial.NewStatus = r.Status THEN NULLIF(LTRIM(RTRIM(historial.Reason)), N'') END AS Motivo
            FROM req.vw_RequestBalance b
            JOIN req.HospitalRequest r ON r.RequestUid = b.RequestUid
            OUTER APPLY (
                SELECT TOP (1) h.NewStatus, h.Reason
                FROM req.RequestStatusHistory h
                WHERE h.HospitalRequestId = r.HospitalRequestId
                    AND r.Status IN ('REJECTED', 'CORRECTION_REQUIRED')
                ORDER BY h.ChangedAtUtc DESC, h.RequestStatusHistoryId DESC
            ) historial
            LEFT JOIN req.Delivery e ON e.HospitalRequestId = r.HospitalRequestId AND e.Status <> 'CANCELLED'
            LEFT JOIN req.DeliveryUnit du ON du.DeliveryId = e.DeliveryId
            LEFT JOIN inv.BloodUnit u ON u.BloodUnitId = du.BloodUnitId
            WHERE b.RequestUid = @uid AND b.SourceModuleCode = @modulo
            ORDER BY e.DeliveredAtUtc, e.DeliveryId, du.DeliveryUnitId;
            """;
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        Agregar(comando, "@uid", SqlDbType.UniqueIdentifier, uid);
        Agregar(comando, "@modulo", SqlDbType.VarChar, Modulo(modulo), 20);
        await conexion.OpenAsync(token);
        await using var lector = await comando.ExecuteReaderAsync(token);
        if (!await lector.ReadAsync(token))
            return null;

        var estado = LeerEstado(lector);
        var motivoColumna = lector.GetOrdinal("Motivo");
        var motivo = lector.IsDBNull(motivoColumna) ? null : lector.GetString(motivoColumna);
        var entregaColumna = lector.GetOrdinal("DeliveryUid");
        var unidadColumna = lector.GetOrdinal("UnitUid");
        var unidadesPorEntrega = new Dictionary<Guid, List<Guid>>();
        do
        {
            if (lector.IsDBNull(unidadColumna))
                continue;
            var entrega = lector.GetGuid(entregaColumna);
            if (!unidadesPorEntrega.TryGetValue(entrega, out var unidades))
                unidadesPorEntrega.Add(entrega, unidades = []);
            unidades.Add(lector.GetGuid(unidadColumna));
        }
        while (await lector.ReadAsync(token));

        return estado with
        {
            Motivo = motivo,
            Entregas = unidadesPorEntrega.Select(x => new EntregaSuministro(Folio("ENT", x.Key), estado.Folio, x.Value)).ToArray()
        };
    }

    public async Task<Disponibilidad> ConsultarDisponibilidadAsync(string componente, string? grupo, string? rh,
        CancellationToken token)
    {
        ValidarComponente(componente);
        const string sql = """
            SELECT (SELECT COUNT(*) FROM inv.vw_AvailableBloodUnit u
                WHERE u.ComponentCode = c.ComponentCode
                    AND (@grupo IS NULL OR u.ABOGroup = @grupo) AND (@rh IS NULL OR u.RhD = @rh))
            FROM cat.ComponentType c
            WHERE c.ComponentCode = @componente AND c.IsActive = 1;
            """;
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        Agregar(comando, "@componente", SqlDbType.VarChar, componente, 40);
        Agregar(comando, "@grupo", SqlDbType.VarChar, grupo, 2);
        Agregar(comando, "@rh", SqlDbType.VarChar, rh switch { "POSITIVO" => "POS", "NEGATIVO" => "NEG", _ => null }, 3);
        await conexion.OpenAsync(token);
        if (await comando.ExecuteScalarAsync(token) is not int cantidad)
            throw new EntradaInvalida("componente", "El componente no está habilitado.");
        return new Disponibilidad(componente, cantidad, reloj.GetUtcNow());
    }

    public Task<LiberacionUnidad> LiberarAsync(Guid unidadUid, string responsable, CancellationToken token) =>
        throw new ConflictoSuministro("Usa la liberación de inventario con una revisión autorizada.");

    public Task<BloqueoUnidad> BloquearAsync(Guid unidadUid, string motivo, CancellationToken token) =>
        throw new ConflictoSuministro("Usa el registro de bloqueos de inventario.");

    public async Task<ResultadoCruce> RegistrarCruceAsync(string folio, Guid unidadUid, ResultadoCruce resultado,
        CancellationToken token)
    {
        await OperarAsync("CRUCE", folio, [unidadUid], resultado, null, LeerEstado, token);
        return resultado;
    }

    public Task<EstadoSolicitud> ReservarAsync(string folio, Guid unidadUid, CancellationToken token) =>
        OperarAsync("RESERVAR", folio, [unidadUid], null, null, LeerEstado, token);

    public Task<EstadoSolicitud> CerrarReservaAsync(string folio, Guid unidadUid, CancellationToken token) =>
        OperarAsync("CERRAR", folio, [unidadUid], null, null, LeerEstado, token);

    public Task<Registro<EntregaSuministro>> EntregarAsync(string folio, Guid uidOperacion,
        IReadOnlyList<Guid> unidades, CancellationToken token) =>
        OperarAsync("ENTREGAR", folio, unidades, null, uidOperacion,
            lector => new Registro<EntregaSuministro>((EstadoRegistro)lector.GetInt32(0),
                new EntregaSuministro(Folio("ENT", lector.GetGuid(1)), folio, unidades)), token);

    public async Task<EntregaSuministro?> ConsultarEntregaAsync(string modulo, string folioEntrega, CancellationToken token)
    {
        if (!IntentarLeerFolio(folioEntrega, "ENT", out var uid))
            return null;
        const string sql = """
            SELECT s.RequestUid, u.UnitUid FROM req.Delivery e
            JOIN req.HospitalRequest s ON s.HospitalRequestId = e.HospitalRequestId
            JOIN req.DeliveryUnit d ON d.DeliveryId = e.DeliveryId
            JOIN inv.BloodUnit u ON u.BloodUnitId = d.BloodUnitId
            WHERE e.DeliveryUid = @uid AND s.SourceModuleCode = @modulo AND e.Status <> 'CANCELLED';
            """;
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(sql, conexion);
        Agregar(comando, "@uid", SqlDbType.UniqueIdentifier, uid);
        Agregar(comando, "@modulo", SqlDbType.VarChar, Modulo(modulo), 20);
        await conexion.OpenAsync(token);
        await using var lector = await comando.ExecuteReaderAsync(token);
        if (!await lector.ReadAsync(token))
            return null;
        var solicitud = Folio("SOL", lector.GetGuid(0));
        var unidades = new List<Guid>();
        do { unidades.Add(lector.GetGuid(1)); } while (await lector.ReadAsync(token));
        unidades.Sort();
        return new EntregaSuministro(folioEntrega, solicitud, unidades.AsReadOnly());
    }

    private async Task<T> OperarAsync<T>(string accion, string folio, IReadOnlyList<Guid> unidades,
        ResultadoCruce? cruce, Guid? operacion, Func<SqlDataReader, T> leer, CancellationToken token)
    {
        var solicitud = LeerFolio(folio, "SOL");
        await using var conexion = new SqlConnection(primaria);
        await using var comando = Procedimiento(conexion, "req.ApplySupplyOperation");
        Agregar(comando, "@accion", SqlDbType.VarChar, accion, 12);
        Agregar(comando, "@solicitud", SqlDbType.UniqueIdentifier, solicitud);
        Agregar(comando, "@unidades", SqlDbType.NVarChar, JsonSerializer.Serialize(unidades), -1);
        Agregar(comando, "@muestra", SqlDbType.UniqueIdentifier, cruce?.UidMuestra);
        Agregar(comando, "@compatible", SqlDbType.Bit, cruce?.Compatible);
        if (protocoloCruce is not null) Agregar(comando, "@protocolo", SqlDbType.VarChar, protocoloCruce, 40);
        Agregar(comando, "@operacion", SqlDbType.UniqueIdentifier, operacion);
        try
        {
            await conexion.OpenAsync(token);
            await using var lector = await comando.ExecuteReaderAsync(token);
            await lector.ReadAsync(token);
            return leer(lector);
        }
        catch (SqlException error) when (error.Number is >= 51201 and <= 51204)
        {
            throw Traducir(error);
        }
    }

    private SqlCommand Procedimiento(SqlConnection conexion, string nombre)
    {
        var comando = new SqlCommand(nombre, conexion) { CommandType = CommandType.StoredProcedure };
        Agregar(comando, "@operador", SqlDbType.UniqueIdentifier, operador);
        return comando;
    }

    private static void Agregar(SqlCommand comando, string nombre, SqlDbType tipo, object? valor, int? longitud = null) =>
        (longitud is { } n ? comando.Parameters.Add(nombre, tipo, n) : comando.Parameters.Add(nombre, tipo))
            .Value = valor ?? DBNull.Value;

    private static EstadoSolicitud LeerEstado(SqlDataReader lector)
    {
        var uid = lector.GetGuid(lector.GetOrdinal("RequestUid"));
        var estado = lector.GetString(lector.GetOrdinal("Status")) switch
        {
            "RECEIVED" => "recibida", "FULFILLED" => "entregada", "CANCELLED" => "cancelada",
            "UNDER_REVIEW" => "en_revision", "CORRECTION_REQUIRED" => "requiere_correccion",
            "REJECTED" => "rechazada", _ => "en_atencion"
        };
        var cantidad = lector.GetInt32(lector.GetOrdinal("RequestedQuantity"));
        var reservadas = lector.GetInt32(lector.GetOrdinal("Reserved"));
        var entregadas = lector.GetInt32(lector.GetOrdinal("Delivered"));
        var parent = lector.GetOrdinal("ParentUid");
        return new EstadoSolicitud(Folio("SOL", uid), estado, cantidad, reservadas, entregadas,
            estado is "cancelada" or "rechazada" ? 0 : cantidad - entregadas, estado == "cancelada" ? cantidad - entregadas : 0,
            lector.IsDBNull(parent) ? null : Folio("SOL", lector.GetGuid(parent)));
    }

    private static Exception Traducir(SqlException error) => error.Number switch
    {
        51201 => new RecursoNoEncontrado("No se encontró la solicitud o unidad indicada."),
        51202 => new EntradaInvalida("componente", "El componente no está habilitado."),
        _ => new ConflictoSuministro(error.Message)
    };

    internal static string Modulo(string modulo) => modulo switch
    {
        "urgencias" => "URGENCIAS", "quirofano" => "QUIROFANO", "piso-hospitalario" => "PISO_HOSPITALARIO",
        _ => throw new EntradaInvalida("modulo", "El módulo no está habilitado.")
    };

    private static void ValidarComponente(string componente)
    {
        if (componente.Length > 40 || componente.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
            throw new EntradaInvalida("componente", "Indica el código de un componente del catálogo.");
    }

    private static string Folio(string prefijo, Guid uid) => $"{prefijo}-{uid:N}";

    private static bool IntentarLeerFolio(string folio, string prefijo, out Guid uid)
    {
        uid = Guid.Empty;
        return folio.StartsWith(prefijo + "-", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParseExact(folio[(prefijo.Length + 1)..], "N", out uid) && uid != Guid.Empty;
    }

    private static Guid LeerFolio(string folio, string prefijo) => IntentarLeerFolio(folio, prefijo, out var uid)
        ? uid : throw new RecursoNoEncontrado("No se encontró el folio indicado.");
}
