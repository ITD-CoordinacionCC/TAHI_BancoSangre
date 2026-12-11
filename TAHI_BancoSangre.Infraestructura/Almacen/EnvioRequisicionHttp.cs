using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using TAHI_BancoSangre.Aplicacion.Almacen;

namespace TAHI_BancoSangre.Infraestructura.Almacen;

public sealed class EnvioRequisicionHttp(HttpClient cliente, Guid? areaAutorizada = null) : IEnvioRequisicionAlmacen
{
    public async Task<ResultadoEnvioRequisicion> EnviarAsync(byte[] peticionGuardada, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(peticionGuardada);
        if (peticionGuardada.Length == 0) throw new ArgumentException("La petición guardada está vacía.", nameof(peticionGuardada));
        if (areaAutorizada is Guid area && !PerteneceAlArea(peticionGuardada, area))
            return new(EstadoEnvioRequisicion.RequiereRevision);

        using var solicitud = new HttpRequestMessage(HttpMethod.Post, "/api/solicitudes-insumos");
        solicitud.Content = new ByteArrayContent(peticionGuardada);
        solicitud.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        try
        {
            using var respuesta = await cliente.SendAsync(solicitud, HttpCompletionOption.ResponseHeadersRead, token);
            var codigo = (int)respuesta.StatusCode;
            if (respuesta.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created)
            {
                // Un acuse incompleto no prueba que la requisición no se haya registrado.
                try
                {
                    await respuesta.Content.LoadIntoBufferAsync(65536, token);
                    using var json = await JsonDocument.ParseAsync(await respuesta.Content.ReadAsStreamAsync(token), cancellationToken: token);
                    if (json.RootElement.ValueKind == JsonValueKind.Object
                        && json.RootElement.TryGetProperty("id", out var id)
                        && id.ValueKind == JsonValueKind.String && Guid.TryParse(id.GetString(), out var uid)
                        && uid != Guid.Empty && json.RootElement.TryGetProperty("folio", out var folio)
                        && folio.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(folio.GetString())
                        && folio.GetString()!.Length <= 60)
                        return new(EstadoEnvioRequisicion.Registrada, uid, folio.GetString(), codigo);
                }
                catch (JsonException) { }
                catch (HttpRequestException) { }
                catch (IOException) { }
                return new(EstadoEnvioRequisicion.PendienteConfirmacion, CodigoHttp: codigo);
            }

            if (codigo is >= 400 and < 500 && codigo is not (408 or 429))
                return new(EstadoEnvioRequisicion.RequiereRevision, CodigoHttp: codigo);
            return new(EstadoEnvioRequisicion.PendienteConfirmacion, CodigoHttp: codigo);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new(EstadoEnvioRequisicion.PendienteConfirmacion);
        }
        catch (HttpRequestException)
        {
            return new(EstadoEnvioRequisicion.PendienteConfirmacion);
        }
    }

    private static bool PerteneceAlArea(byte[] peticion, Guid area)
    {
        try
        {
            using var json = JsonDocument.Parse(peticion);
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("areaSolicitanteId", out var propiedad)
                && propiedad.ValueKind == JsonValueKind.String
                && propiedad.TryGetGuid(out var uid) && uid == area;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
