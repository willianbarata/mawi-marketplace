using System.Globalization;
using System.Text;

namespace Mawi.Market.SharedKernel.ValueObjects;

/// <summary>Funções de normalização de texto usadas pelos value objects.</summary>
public static class Normalize
{
    public static string DigitsOnly(string? input) =>
        input is null ? string.Empty : new string(input.Where(char.IsAsciiDigit).ToArray());

    /// <summary>Remove acentos: "Ação" → "Acao".</summary>
    public static string RemoveDiacritics(string input)
    {
        var normalized = input.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(c);
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}
