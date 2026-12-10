using System.Net;
using System.Text.Json;
using TAHI_BancoSangre.Aplicacion.Almacen;

namespace TAHI_BancoSangre.Infraestructura.Almacen;

// Usa la propuesta docs/almacen.openapi.yml. No habilitar hasta acordar contrato y seguridad.
public sealed class ConsultaInsumoHttp(HttpClient cliente) : IConsultaInsumoAlmacen
{
    public async Task<ResultadoConsultaInsumo> ConsultarAsync(string clave, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clave);
        if (clave.Length > 128 || clave.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw new ArgumentException("Clave inválida.", nameof(clave));
        try
        {
            using var respuesta = await cliente.GetAsync($"/api/v1/insumos/{Uri.EscapeDataString(clave)}/disponibilidad",
                HttpCompletionOption.ResponseHeadersRead, token);
            if (respuesta.StatusCode == HttpStatusCode.NotFound) return new(EstadoConsultaInsumo.NoEncontrada);
            if (respuesta.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new(EstadoConsultaInsumo.SinAcceso);
            if (respuesta.StatusCode != HttpStatusCode.OK) return new(EstadoConsultaInsumo.Indisponible);
            await respuesta.Content.LoadIntoBufferAsync(65536, token);
            using var json = await JsonDocument.ParseAsync(await respuesta.Content.ReadAsStreamAsync(token), cancellationToken: token);
            var raiz = json.RootElement;
            if (raiz.ValueKind != JsonValueKind.Object
                || !raiz.TryGetProperty("insumoId", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() != clave
                || !raiz.TryGetProperty("disponibles", out var cantidad) || !cantidad.TryGetDecimal(out var disponibles) || disponibles < 0)
                return new(EstadoConsultaInsumo.Indisponible);
            string? unidad = null;
            if (raiz.TryGetProperty("unidadMedida", out var medida))
            {
                if (medida.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(medida.GetString()) || medida.GetString()!.Length > 128)
                    return new(EstadoConsultaInsumo.Indisponible);
                unidad = medida.GetString();
            }
            return new(EstadoConsultaInsumo.Confirmada, disponibles, unidad);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return new(EstadoConsultaInsumo.Indisponible); }
        catch (HttpRequestException) { return new(EstadoConsultaInsumo.Indisponible); }
        catch (IOException) { return new(EstadoConsultaInsumo.Indisponible); }
        catch (JsonException) { return new(EstadoConsultaInsumo.Indisponible); }
        catch (InvalidOperationException) { return new(EstadoConsultaInsumo.Indisponible); }
    }
}
