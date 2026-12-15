namespace Mawi.Market.SharedKernel.Domain;

/// <summary>Geração de identificadores UUID v7 (ordenáveis por tempo) — decisão A8.</summary>
public static class Ids
{
    public static Guid New() => Guid.CreateVersion7();
}
