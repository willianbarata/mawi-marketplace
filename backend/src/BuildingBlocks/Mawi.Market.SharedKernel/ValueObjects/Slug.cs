using System.Text;
using System.Text.RegularExpressions;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.SharedKernel.ValueObjects;

/// <summary>Identificador amigável para URLs: "Camiseta Básica Azul" → "camiseta-basica-azul".</summary>
public sealed partial record Slug
{
    private Slug(string value) => Value = value;

    public string Value { get; }

    public static Slug From(string text)
    {
        var plain = Normalize.RemoveDiacritics(text ?? string.Empty).ToLowerInvariant();
        var builder = new StringBuilder(plain.Length);
        var lastDash = true;
        foreach (var c in plain)
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                builder.Append(c);
                lastDash = false;
            }
            else if (!lastDash)
            {
                builder.Append('-');
                lastDash = true;
            }
        }

        var value = builder.ToString().Trim('-');
        if (value.Length > 80)
        {
            value = value[..80].TrimEnd('-');
        }

        return new Slug(value.Length == 0 ? "item" : value);
    }

    public static Result<Slug> Parse(string? input)
    {
        var value = (input ?? string.Empty).Trim();
        if (!SlugRegex().IsMatch(value))
        {
            return Error.Validation("slug.invalid", "Use apenas letras minúsculas, números e hífens.");
        }

        return new Slug(value);
    }

    public override string ToString() => Value;

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugRegex();
}
