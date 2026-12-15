using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.SharedKernel.ValueObjects;

/// <summary>CEP com 8 dígitos.</summary>
public sealed record Cep
{
    private Cep(string value) => Value = value;

    public string Value { get; }

    public string Formatted => $"{Value[..5]}-{Value[5..]}";

    public static Result<Cep> Create(string? input)
    {
        var digits = Normalize.DigitsOnly(input);
        if (digits.Length != 8 || digits == "00000000")
        {
            return Error.Validation("cep.invalid", "CEP inválido.");
        }

        return new Cep(digits);
    }

    public override string ToString() => Formatted;
}
