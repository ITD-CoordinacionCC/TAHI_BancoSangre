namespace TAHI_BancoSangre.Aplicacion;

public sealed class EntradaInvalida(string campo, string mensaje) : Exception(mensaje)
{
    public string Campo { get; } = campo;
}

public sealed class RecursoNoEncontrado(string mensaje) : Exception(mensaje);
public sealed class ConflictoSuministro(string mensaje) : Exception(mensaje);

internal static class Entrada
{
    public static Guid Uid(Guid valor, string campo)
    {
        if (valor == Guid.Empty)
        {
            throw new EntradaInvalida(campo, "Proporciona un UID válido.");
        }

        return valor;
    }

    public static string Texto(string? valor, string campo, int maximo = 128)
    {
        var texto = valor?.Trim();
        if (string.IsNullOrEmpty(texto) || texto.Length > maximo)
        {
            throw new EntradaInvalida(campo, $"Captura un valor de 1 a {maximo} caracteres.");
        }

        return texto;
    }

    public static int CantidadPositiva(int valor) => valor > 0
        ? valor
        : throw new EntradaInvalida("cantidad", "La cantidad debe ser mayor que cero.");

    public static string Codigo(string? valor, string campo, int maximo)
    {
        var codigo = Texto(valor, campo, maximo).ToUpperInvariant();
        if (codigo.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')))
            throw new EntradaInvalida(campo, "Usa letras ASCII, números, guion o guion bajo.");
        return codigo;
    }

    public static string? Grupo(string? valor)
    {
        var grupo = valor?.Trim().ToUpperInvariant();
        return grupo switch
        {
            null or "A" or "B" or "AB" or "O" => grupo,
            _ => throw new EntradaInvalida("grupo", "Usa A, B, AB u O.")
        };
    }

    public static string? Rh(string? valor)
    {
        var rh = valor?.Trim().ToUpperInvariant();
        return rh switch
        {
            null or "POSITIVO" or "NEGATIVO" => rh,
            _ => throw new EntradaInvalida("rh", "Usa POSITIVO o NEGATIVO.")
        };
    }
}

public enum EstadoRegistro
{
    Creado,
    Existente,
    Conflicto
}

public sealed record Registro<T>(EstadoRegistro Estado, T Dato);
