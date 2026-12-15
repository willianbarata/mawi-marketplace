using System.Globalization;

namespace Mawi.Market.SharedKernel.ValueObjects;

/// <summary>
/// Valor monetário (BRL por padrão). Totais com 2 casas, arredondamento AwayFromZero
/// (docs/11-convencoes.md §3). Nunca use double/float para dinheiro.
/// </summary>
public readonly record struct Money : IComparable<Money>
{
    public const string DefaultCurrency = "BRL";

    private readonly string? _currency;

    public Money(decimal amount, string currency = DefaultCurrency)
    {
        if (string.IsNullOrWhiteSpace(currency) || currency.Length != 3)
        {
            throw new ArgumentException("Moeda deve ter 3 letras (ISO 4217).", nameof(currency));
        }

        Amount = amount;
        _currency = currency.ToUpperInvariant();
    }

    public decimal Amount { get; }

    public string Currency => _currency ?? DefaultCurrency;

    public static Money Zero => new(0m);

    public bool IsZero => Amount == 0m;

    public bool IsNegative => Amount < 0m;

    public static Money Brl(decimal amount) => new(amount);

    /// <summary>Arredonda para centavos.</summary>
    public Money Round() => new(decimal.Round(Amount, 2, MidpointRounding.AwayFromZero), Currency);

    public Money Multiply(decimal factor) => new(Amount * factor, Currency);

    public Money Percent(decimal percentage) => new(Amount * percentage / 100m, Currency);

    public static Money operator +(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return new Money(left.Amount + right.Amount, left.Currency);
    }

    public static Money operator -(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return new Money(left.Amount - right.Amount, left.Currency);
    }

    public static Money operator *(Money money, decimal factor) => money.Multiply(factor);

    public static Money operator -(Money money) => new(-money.Amount, money.Currency);

    public static bool operator >(Money left, Money right) => left.CompareTo(right) > 0;

    public static bool operator <(Money left, Money right) => left.CompareTo(right) < 0;

    public static bool operator >=(Money left, Money right) => left.CompareTo(right) >= 0;

    public static bool operator <=(Money left, Money right) => left.CompareTo(right) <= 0;

    public int CompareTo(Money other)
    {
        EnsureSameCurrency(this, other);
        return Amount.CompareTo(other.Amount);
    }

    /// <summary>
    /// Rateia o valor em partes proporcionais aos pesos. A diferença de centavos
    /// vai para a parte de maior peso (RN-SAL-04).
    /// </summary>
    public IReadOnlyList<Money> Allocate(IReadOnlyList<decimal> weights)
    {
        ArgumentNullException.ThrowIfNull(weights);
        if (weights.Count == 0)
        {
            throw new ArgumentException("Informe ao menos um peso.", nameof(weights));
        }

        var totalWeight = weights.Sum();
        if (totalWeight <= 0)
        {
            throw new ArgumentException("A soma dos pesos deve ser positiva.", nameof(weights));
        }

        var total = Round().Amount;
        var parts = weights
            .Select(w => decimal.Round(total * w / totalWeight, 2, MidpointRounding.AwayFromZero))
            .ToArray();

        var remainder = total - parts.Sum();
        if (remainder != 0)
        {
            var maxIndex = 0;
            for (var i = 1; i < weights.Count; i++)
            {
                if (weights[i] > weights[maxIndex])
                {
                    maxIndex = i;
                }
            }

            parts[maxIndex] += remainder;
        }

        var currency = Currency;
        return parts.Select(p => new Money(p, currency)).ToArray();
    }

    /// <summary>Divide em N partes iguais; os centavos restantes vão para as primeiras partes.</summary>
    public IReadOnlyList<Money> Split(int parts)
    {
        if (parts <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(parts), "Número de partes deve ser positivo.");
        }

        var cents = (long)(Round().Amount * 100m);
        var baseCents = cents / parts;
        var extra = cents % parts;
        var currency = Currency;
        return Enumerable.Range(0, parts)
            .Select(i => new Money((baseCents + (i < extra ? 1 : 0)) / 100m, currency))
            .ToArray();
    }

    public override string ToString() =>
        Currency == DefaultCurrency
            ? Amount.ToString("C2", CultureInfo.GetCultureInfo("pt-BR"))
            : $"{Currency} {Amount.ToString("N2", CultureInfo.InvariantCulture)}";

    private static void EnsureSameCurrency(Money left, Money right)
    {
        if (!string.Equals(left.Currency, right.Currency, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Moedas diferentes: {left.Currency} e {right.Currency}.");
        }
    }
}
