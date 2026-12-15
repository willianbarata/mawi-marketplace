using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.SharedKernel.ValueObjects;

/// <summary>
/// CNPJ validado. Suporta o formato numérico e o novo CNPJ alfanumérico
/// (12 primeiras posições 0-9/A-Z + 2 dígitos verificadores numéricos), cujo cálculo
/// usa o valor ASCII do caractere menos 48.
/// </summary>
public sealed record Cnpj
{
    private static readonly int[] Weights1 = [5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];
    private static readonly int[] Weights2 = [6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];

    private Cnpj(string value) => Value = value;

    public string Value { get; }

    public bool IsAlphanumeric => Value.Take(12).Any(char.IsLetter);

    public string Formatted => $"{Value[..2]}.{Value[2..5]}.{Value[5..8]}/{Value[8..12]}-{Value[12..]}";

    public static Result<Cnpj> Create(string? input)
    {
        var value = new string((input ?? string.Empty)
            .Where(char.IsLetterOrDigit)
            .Select(char.ToUpperInvariant)
            .ToArray());

        if (value.Length != 14
            || !value.Take(12).All(c => char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c))
            || !char.IsAsciiDigit(value[12])
            || !char.IsAsciiDigit(value[13])
            || value.All(c => c == value[0]))
        {
            return Error.Validation("cnpj.invalid", "CNPJ inválido.");
        }

        var dv1 = CheckDigit(value, Weights1);
        var dv2 = CheckDigit(value, Weights2);
        if (value[12] - '0' != dv1 || value[13] - '0' != dv2)
        {
            return Error.Validation("cnpj.invalid", "CNPJ inválido.");
        }

        return new Cnpj(value);
    }

    public static bool IsValid(string? input) => Create(input).IsSuccess;

    public override string ToString() => Formatted;

    private static int CheckDigit(string value, int[] weights)
    {
        var sum = 0;
        for (var i = 0; i < weights.Length; i++)
        {
            sum += (value[i] - '0') * weights[i];
        }

        var rest = sum % 11;
        return rest < 2 ? 0 : 11 - rest;
    }
}
