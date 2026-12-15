namespace Mawi.Market.SharedKernel.ValueObjects;

/// <summary>Quantidade com até 3 casas decimais (kg, m, L) e unidade de medida.</summary>
public readonly record struct Quantity
{
    private readonly string? _unit;

    public Quantity(decimal value, string unit = "UN")
    {
        if (decimal.Round(value, 3) != value)
        {
            throw new ArgumentException("Quantidade aceita no máximo 3 casas decimais.", nameof(value));
        }

        if (string.IsNullOrWhiteSpace(unit))
        {
            throw new ArgumentException("Unidade é obrigatória.", nameof(unit));
        }

        Value = value;
        _unit = unit.ToUpperInvariant();
    }

    public decimal Value { get; }

    public string Unit => _unit ?? "UN";

    public bool IsZeroOrNegative => Value <= 0m;

    public static Quantity Units(decimal value) => new(value);

    public override string ToString() => $"{Value:0.###} {Unit}";
}
