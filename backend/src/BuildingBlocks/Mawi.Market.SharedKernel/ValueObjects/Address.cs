using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.SharedKernel.ValueObjects;

/// <summary>Endereço brasileiro.</summary>
public sealed record Address
{
    private static readonly HashSet<string> Ufs =
    [
        "AC", "AL", "AP", "AM", "BA", "CE", "DF", "ES", "GO", "MA", "MT", "MS", "MG", "PA",
        "PB", "PR", "PE", "PI", "RJ", "RN", "RS", "RO", "RR", "SC", "SP", "SE", "TO",
    ];

    private Address()
    {
    }

    public string ZipCode { get; private init; } = string.Empty;

    public string Street { get; private init; } = string.Empty;

    public string Number { get; private init; } = string.Empty;

    public string? Complement { get; private init; }

    public string District { get; private init; } = string.Empty;

    public string City { get; private init; } = string.Empty;

    /// <summary>Código IBGE do município (necessário para documentos fiscais).</summary>
    public string? CityIbgeCode { get; private init; }

    public string State { get; private init; } = string.Empty;

    public string? Reference { get; private init; }

    public double? Latitude { get; private init; }

    public double? Longitude { get; private init; }

    public static Result<Address> Create(
        string? zipCode,
        string? street,
        string? number,
        string? district,
        string? city,
        string? state,
        string? complement = null,
        string? reference = null,
        string? cityIbgeCode = null,
        double? latitude = null,
        double? longitude = null)
    {
        var errors = new Dictionary<string, string[]>();
        var cep = Cep.Create(zipCode);
        if (cep.IsFailure)
        {
            errors["zipCode"] = [cep.Error.Message];
        }

        if (string.IsNullOrWhiteSpace(street))
        {
            errors["street"] = ["Informe a rua."];
        }

        if (string.IsNullOrWhiteSpace(number))
        {
            errors["number"] = ["Informe o número (ou S/N)."];
        }

        if (string.IsNullOrWhiteSpace(district))
        {
            errors["district"] = ["Informe o bairro."];
        }

        if (string.IsNullOrWhiteSpace(city))
        {
            errors["city"] = ["Informe a cidade."];
        }

        var uf = (state ?? string.Empty).Trim().ToUpperInvariant();
        if (!Ufs.Contains(uf))
        {
            errors["state"] = ["UF inválida."];
        }

        if (errors.Count > 0)
        {
            return Error.ValidationFields(errors);
        }

        return new Address
        {
            ZipCode = cep.Value.Value,
            Street = street!.Trim(),
            Number = number!.Trim(),
            Complement = string.IsNullOrWhiteSpace(complement) ? null : complement.Trim(),
            District = district!.Trim(),
            City = city!.Trim(),
            State = uf,
            Reference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim(),
            CityIbgeCode = cityIbgeCode,
            Latitude = latitude,
            Longitude = longitude,
        };
    }

    public override string ToString() =>
        $"{Street}, {Number}{(Complement is null ? string.Empty : " - " + Complement)} - {District}, {City}/{State} - {ZipCode[..5]}-{ZipCode[5..]}";
}
