using System.Net;
using System.Text.Json;
using TAHI_BancoSangre.Aplicacion.Almacen;

namespace TAHI_BancoSangre.Infraestructura.Almacen;

// Basado en el controlador publicado de Almacén; el entorno y su contrato deben confirmarse.
public sealed class ConsultaInsumoHttp(HttpClient cliente, string unidad, string almacen) : IConsultaInsumoAlmacen
{
    public async Task<ResultadoConsultaInsumo> ConsultarAsync(string clave, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clave);
        if (clave.Length > 128 || clave.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw new ArgumentException("Clave inválida.", nameof(clave));
        ArgumentException.ThrowIfNullOrWhiteSpace(unidad);
        ArgumentException.ThrowIfNullOrWhiteSpace(almacen);
        if (unidad.Length > 128 || almacen.Length > 128 || unidad != unidad.Trim() || almacen != almacen.Trim())
            throw new ArgumentException("La unidad y el almacén configurados son inválidos.");
        try
        {
            var ruta = $"/api/inventario?unidad={Uri.EscapeDataString(unidad)}&almacen={Uri.EscapeDataString(almacen)}&clave={Uri.EscapeDataString(clave)}";
            using var respuesta = await cliente.GetAsync(ruta,
                HttpCompletionOption.ResponseHeadersRead, token);
            if (respuesta.StatusCode == HttpStatusCode.NotFound) return new(EstadoConsultaInsumo.NoEncontrada);
            if (respuesta.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new(EstadoConsultaInsumo.SinAcceso);
            if (respuesta.StatusCode != HttpStatusCode.OK) return new(EstadoConsultaInsumo.Indisponible);
            await respuesta.Content.LoadIntoBufferAsync(65536, token);
            using var json = await JsonDocument.ParseAsync(await respuesta.Content.ReadAsStreamAsync(token), cancellationToken: token);
            var raiz = json.RootElement;
            if (raiz.ValueKind != JsonValueKind.Array)
                return new(EstadoConsultaInsumo.Indisponible);
            if (raiz.GetArrayLength() == 0)
                return new(EstadoConsultaInsumo.SinCoincidencias);
            decimal total = 0;
            foreach (var fila in raiz.EnumerateArray())
            {
                if (fila.ValueKind != JsonValueKind.Object
                    || !fila.TryGetProperty("clave", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() != clave
                    || !fila.TryGetProperty("libre", out var cantidad) || cantidad.ValueKind != JsonValueKind.Number
                    || !cantidad.TryGetDecimal(out var libre) || libre < 0)
                    return new(EstadoConsultaInsumo.Indisponible);
                total = checked(total + libre);
            }
            // La respuesta publicada no identifica la unidad de medida ni confirma el catálogo para una lista vacía.
            return new(EstadoConsultaInsumo.Confirmada, total);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return new(EstadoConsultaInsumo.Indisponible); }
        catch (HttpRequestException) { return new(EstadoConsultaInsumo.Indisponible); }
        catch (IOException) { return new(EstadoConsultaInsumo.Indisponible); }
        catch (JsonException) { return new(EstadoConsultaInsumo.Indisponible); }
        catch (InvalidOperationException) { return new(EstadoConsultaInsumo.Indisponible); }
        catch (OverflowException) { return new(EstadoConsultaInsumo.Indisponible); }
    }
}
