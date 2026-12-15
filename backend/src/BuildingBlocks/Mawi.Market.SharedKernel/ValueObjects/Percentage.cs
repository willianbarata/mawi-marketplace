namespace Mawi.Market.SharedKernel.ValueObjects;

/// <summary>Percentual entre 0 e 100 (inclusive).</summary>
public readonly record struct Percentage
{
    public Percentage(decimal value)
    {
        if (value is < 0m or > 100m)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "Percentual deve estar entre 0 e 100.");
        }

        Value = value;
    }

    public decimal Value { get; }

    public decimal AsFraction => Value / 100m;

    public Money ApplyTo(Money money) => money.Percent(Value);

    public override string ToString() => $"{Value:0.##}%";
}
