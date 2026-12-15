using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.SharedKernel.ValueObjects;

/// <summary>
/// Telefone brasileiro em formato E.164 sem o "+" (ex.: 5511987654321).
/// Aceita entrada em qualquer formato: "(11) 98765-4321", "+55 11 98765 4321", "11987654321".
/// </summary>
public sealed record Phone
{
    private Phone(string value) => Value = value;

    /// <summary>Somente dígitos com DDI 55.</summary>
    public string Value { get; }

    public string AreaCode => Value[2..4];

    public string Number => Value[4..];

    public bool IsMobile => Number.Length == 9 && Number[0] == '9';

    public string Formatted => IsMobile
        ? $"({AreaCode}) {Number[..5]}-{Number[5..]}"
        : $"({AreaCode}) {Number[..4]}-{Number[4..]}";

    /// <summary>Número no formato usado pela WhatsApp Cloud API.</summary>
    public string WhatsApp => Value;

    public static Result<Phone> Create(string? input)
    {
        var digits = Normalize.DigitsOnly(input);
        if (digits.StartsWith("55", StringComparison.Ordinal) && digits.Length is 12 or 13)
        {
            digits = digits[2..];
        }

        if (digits.StartsWith('0'))
        {
            digits = digits.TrimStart('0');
        }

        // DDD (2) + número fixo (8) ou celular (9 começando com 9)
        var valid = digits.Length switch
        {
            10 => digits[2] is >= '2' and <= '5',
            11 => digits[2] == '9',
            _ => false,
        };

        if (!valid || digits[0] == '0' || digits[1] == '0')
        {
            return Error.Validation("phone.invalid", "Telefone inválido.");
        }

        return new Phone("55" + digits);
    }

    public override string ToString() => Formatted;
}
