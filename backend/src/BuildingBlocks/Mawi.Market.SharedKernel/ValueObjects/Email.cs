using System.Text.RegularExpressions;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.SharedKernel.ValueObjects;

/// <summary>E-mail normalizado em minúsculas.</summary>
public sealed partial record Email
{
    private Email(string value) => Value = value;

    public string Value { get; }

    public static Result<Email> Create(string? input)
    {
        var value = (input ?? string.Empty).Trim().ToLowerInvariant();
        if (value.Length is 0 or > 254 || !EmailRegex().IsMatch(value))
        {
            return Error.Validation("email.invalid", "E-mail inválido.");
        }

        return new Email(value);
    }

    public override string ToString() => Value;

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]{2,}$", RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();
}
