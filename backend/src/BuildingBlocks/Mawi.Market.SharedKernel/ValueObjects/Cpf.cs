using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.SharedKernel.ValueObjects;

/// <summary>CPF validado (11 dígitos com dígitos verificadores). Armazenado só com números.</summary>
public sealed record Cpf
{
    private Cpf(string value) => Value = value;

    public string Value { get; }

    public string Formatted => $"{Value[..3]}.{Value[3..6]}.{Value[6..9]}-{Value[9..]}";

    /// <summary>Versão mascarada para logs e telas públicas (LGPD): ***.456.789-**.</summary>
    public string Masked => $"***.{Value[3..6]}.{Value[6..9]}-**";

    public static Result<Cpf> Create(string? input)
    {
        var digits = Normalize.DigitsOnly(input);
        if (digits.Length != 11 || digits.All(c => c == digits[0]))
        {
            return Error.Validation("cpf.invalid", "CPF inválido.");
        }

        var dv1 = CheckDigit(digits, 9, 10);
        var dv2 = CheckDigit(digits, 10, 11);
        if (digits[9] - '0' != dv1 || digits[10] - '0' != dv2)
        {
            return Error.Validation("cpf.invalid", "CPF inválido.");
        }

        return new Cpf(digits);
    }

    public static bool IsValid(string? input) => Create(input).IsSuccess;

    public override string ToString() => Formatted;

    private static int CheckDigit(string digits, int length, int startWeight)
    {
        var sum = 0;
        for (var i = 0; i < length; i++)
        {
            sum += (digits[i] - '0') * (startWeight - i);
        }

        var rest = sum % 11;
        return rest < 2 ? 0 : 11 - rest;
    }
}
