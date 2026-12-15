using Mawi.Market.Modules.Sellers.Domain;
using Mawi.Market.SharedKernel.ValueObjects;

namespace Mawi.Market.Modules.Sellers.Application;

/// <summary>Endereço e telefone que a base pública traz junto (preenchem o assistente).</summary>
public sealed record CnpjLookupResult(CompanyRecord Company, Address? Address, string? Phone);

/// <summary>Consulta de CNPJ em base pública (RN-SEL-05). Piloto: BrasilAPI.</summary>
public interface ICnpjLookup
{
    /// <summary>Nulo quando o CNPJ não existe na base.</summary>
    Task<CnpjLookupResult?> LookupAsync(Cnpj cnpj, CancellationToken cancellationToken);
}

public sealed class SellersOptions
{
    public const string Section = "Sellers";

    /// <summary>"simulated" (dev/testes) ou "brasilapi".</summary>
    public string CnpjProvider { get; set; } = "simulated";
}

/// <summary>Data de hoje no fuso do piloto (vencimento de licença é por dia, não por hora).</summary>
internal static class LocalDate
{
    private static readonly TimeSpan Brasilia = TimeSpan.FromHours(-3);

    public static DateOnly Today(DateTimeOffset utcNow) => DateOnly.FromDateTime(utcNow.ToOffset(Brasilia).DateTime);
}
