using System.Data;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using TAHI_BancoSangre.Aplicacion;
using TAHI_BancoSangre.Aplicacion.Inventario;
using TAHI_BancoSangre.Aplicacion.Solicitudes;

namespace TAHI_BancoSangre.Infraestructura.SqlServer;

public sealed class ControlOperativoSqlServer(string primaria, Guid actor)
    : IControlInventario, IControlRefrigeracion, ICambiosSolicitud
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task TrasladarAsync(TrasladarUnidad datos, CancellationToken token) =>
        EscribirAsync("inv.TransferBloodUnit", token, Uid("@unidad", datos.UnidadUid),
            Uid("@origen", datos.UbicacionOrigenUid), Uid("@destino", datos.UbicacionDestinoUid),
            Uid("@op", datos.OperacionUid), Uid("@actor", actor), Texto("@motivo", datos.Motivo, 500));

    public Task DarBajaAsync(DarBajaUnidad datos, CancellationToken token) =>
        EscribirAsync("inv.DiscardBloodUnit", token, Uid("@unidad", datos.UnidadUid),
            Uid("@op", datos.OperacionUid), Uid("@actor", actor), Texto("@motivo", datos.Motivo, 500),
            Texto("@destino", datos.Destino, 120));

    public Task<ConciliacionInventario> ConciliarAsync(ConciliarInventario datos, CancellationToken token) =>
        LeerAsync<ConciliacionInventario>("inv.ReconcileBloodInventory", token,
            Uid("@ubicacion", datos.UbicacionUid), Uid("@op", datos.OperacionUid), Uid("@actor", actor),
            Texto("@observadas", JsonSerializer.Serialize(datos.UnidadesObservadas, Json), -1),
            Texto("@motivo", datos.Motivo, 500));

    public Task<IReadOnlyList<AlertaCaducidad>> AlertasAsync(DateTimeOffset ahora, DateTimeOffset hasta, CancellationToken token) =>
        LeerAsync<IReadOnlyList<AlertaCaducidad>>("inv.ListExpiryAlerts", token, listaVaciaSiNull: true,
            Fecha("@ahora", ahora), Fecha("@hasta", hasta));

    public Task<TrazabilidadUnidad> TrazarAsync(Guid unidadUid, CancellationToken token) =>
        LeerAsync<TrazabilidadUnidad>("inv.TraceBloodUnit", token, Uid("@unidad", unidadUid));

    public Task RegistrarLecturaAsync(RegistrarLecturaTemperatura datos, CancellationToken token) =>
        EscribirAsync("inv.RecordTemperature", token, Uid("@equipo", datos.EquipoUid), Uid("@evento", datos.EventoUid),
            Fecha("@fecha", datos.MedidaUtc), new SqlParameter("@celsius", SqlDbType.Decimal)
            { Precision = 6, Scale = 2, Value = datos.Celsius }, Codigo("@origen", datos.Origen, 40));

    public Task<DatosTemperatura> TemperaturaAsync(Guid equipoUid, CancellationToken token) =>
        LeerAsync<DatosTemperatura>("inv.ReadEquipmentTemperature", token, Uid("@equipo", equipoUid));

    public Task<EquipoRefrigeracion> EquipoAsync(Guid equipoUid, CancellationToken token) =>
        LeerAsync<EquipoRefrigeracion>("inv.ReadRefrigerationEquipment", token, Uid("@equipo", equipoUid));

    public Task ResolverIncidenciaAsync(ResolverIncidenciaConservacion datos, CancellationToken token) =>
        EscribirAsync("inv.ResolveConservationUnit", token, Uid("@incidencia", datos.IncidenciaUid),
            Uid("@unidad", datos.UnidadUid), Uid("@op", datos.OperacionUid), Uid("@actor", actor),
            Codigo("@disposicion", datos.Disposicion, 20), Texto("@evidencia", datos.Evidencia, 500));

    public Task ConfirmarRespaldoAsync(ConfirmarRespaldoRefrigeracion datos, CancellationToken token) =>
        EscribirAsync("inv.ConfirmBackupPower", token, Uid("@incidencia", datos.IncidenciaUid),
            Uid("@op", datos.OperacionUid), Uid("@actor", actor), Codigo("@estado", datos.Resultado, 20),
            new SqlParameter("@recuperado", SqlDbType.Bit) { Value = datos.EquipoRecuperado!.Value },
            Texto("@evidencia", datos.Evidencia, 500));

    public Task ModificarAsync(CambioSolicitud datos, CancellationToken token) =>
        EscribirAsync("req.EditSupplyRequest", token, Uid("@solicitud", datos.SolicitudUid),
            Codigo("@modulo", SuministroSqlServer.Modulo(datos.Modulo), 20), Uid("@op", datos.OperacionUid), Uid("@actor", actor),
            new SqlParameter("@cantidad", SqlDbType.Int) { Value = datos.Cantidad },
            Codigo("@prioridad", datos.Prioridad, 12), Texto("@motivo", datos.Motivo, 500));

    public Task RevisarAsync(RevisionSolicitud datos, CancellationToken token) =>
        EscribirAsync("req.ReviewSupplyRequest", token, Uid("@solicitud", datos.SolicitudUid),
            Uid("@op", datos.OperacionUid), Uid("@actor", actor), Codigo("@decision", datos.Decision, 24),
            Codigo("@prioridad", datos.Prioridad, 12), Uid("@triage", datos.TriageUid), Texto("@motivo", datos.Motivo, 500));

    private async Task EscribirAsync(string procedimiento, CancellationToken token, params SqlParameter[] parametros)
    {
        await EjecutarAsync(procedimiento, (comando, ct) => comando.ExecuteNonQueryAsync(ct), parametros, token);
    }

    private Task<T> LeerAsync<T>(string procedimiento, CancellationToken token, params SqlParameter[] parametros) =>
        LeerAsync<T>(procedimiento, token, listaVaciaSiNull: false, parametros);

    private Task<T> LeerAsync<T>(string procedimiento, CancellationToken token, bool listaVaciaSiNull,
        params SqlParameter[] parametros) =>
        EjecutarAsync(procedimiento, async (comando, ct) =>
        {
            await using var lector = await comando.ExecuteReaderAsync(ct);
            var respuesta = new StringBuilder();
            var nullRecibido = false;
            while (await lector.ReadAsync(ct))
            {
                if (lector.IsDBNull(0)) nullRecibido = true;
                else respuesta.Append(lector.GetString(0));
            }
            if (listaVaciaSiNull && nullRecibido && respuesta.Length == 0) respuesta.Append("[]");
            return JsonSerializer.Deserialize<T>(respuesta.ToString(), Json)
                ?? throw new InvalidOperationException("El procedimiento no devolvió el resultado esperado.");
        }, parametros, token);

    private async Task<T> EjecutarAsync<T>(string procedimiento, Func<SqlCommand, CancellationToken, Task<T>> operacion,
        SqlParameter[] parametros, CancellationToken token)
    {
        await using var conexion = new SqlConnection(primaria);
        await using var comando = new SqlCommand(procedimiento, conexion) { CommandType = CommandType.StoredProcedure };
        comando.Parameters.AddRange(parametros);
        try
        {
            await conexion.OpenAsync(token);
            return await operacion(comando, token);
        }
        catch (SqlException error) when (error.Number == 51404)
        {
            throw new RecursoNoEncontrado(error.Message);
        }
        catch (SqlException error) when (error.Number is 51409 or 51412)
        {
            throw new ConflictoSuministro(error.Message);
        }
    }

    private static SqlParameter Uid(string clave, Guid? valor) =>
        new(clave, SqlDbType.UniqueIdentifier) { Value = (object?)valor ?? DBNull.Value };
    private static SqlParameter Fecha(string clave, DateTimeOffset valor) =>
        new(clave, SqlDbType.DateTime2) { Scale = 3, Value = valor.UtcDateTime };
    private static SqlParameter Texto(string clave, string? valor, int longitud) =>
        new(clave, SqlDbType.NVarChar, longitud) { Value = (object?)valor ?? DBNull.Value };
    private static SqlParameter Codigo(string clave, string? valor, int longitud) =>
        new(clave, SqlDbType.VarChar, longitud) { Value = (object?)valor ?? DBNull.Value };
}
