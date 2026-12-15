namespace Mawi.Market.SharedKernel.Domain;

/// <summary>Colunas de auditoria preenchidas automaticamente pela infraestrutura.</summary>
public interface IAuditable
{
    DateTimeOffset CreatedAt { get; }

    Guid? CreatedBy { get; }

    DateTimeOffset? UpdatedAt { get; }

    Guid? UpdatedBy { get; }
}

/// <summary>Exclusão lógica.</summary>
public interface ISoftDeletable
{
    DateTimeOffset? DeletedAt { get; }
}
