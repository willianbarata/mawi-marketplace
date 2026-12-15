namespace Mawi.Market.SharedKernel.Domain;

/// <summary>Violação de invariante que indica erro de programação (não erro de negócio esperado).</summary>
public sealed class DomainException : Exception
{
    public DomainException(string message)
        : base(message)
    {
    }

    public DomainException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public DomainException()
    {
    }
}
