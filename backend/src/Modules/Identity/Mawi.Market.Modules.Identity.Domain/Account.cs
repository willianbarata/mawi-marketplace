using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.ValueObjects;

namespace Mawi.Market.Modules.Identity.Domain;

public readonly record struct AccountId(Guid Value)
{
    public static AccountId New() => new(Ids.New());

    public override string ToString() => Value.ToString();
}

public enum AccountStatus
{
    Active = 0,
    Blocked = 1,
    Deleted = 2,
}

public sealed record AccountCreated(AccountId AccountId) : DomainEvent;

public sealed record AccountBlocked(AccountId AccountId, string Reason) : DomainEvent;

public sealed record AccountDeleted(AccountId AccountId) : DomainEvent;

/// <summary>
/// Uma conta por pessoa (docs/20 §20.1). O telefone verificado é a identidade principal (RN-IDN-06);
/// CPF só quando necessário e único entre contas (RN-IDN-01).
/// </summary>
public sealed class Account : AggregateRoot<AccountId>
{
    public const int NameMaxLength = 120;
    public const int EmailMaxLength = 254;

    private readonly List<string> _permissions = [];

    private Account()
    {
    }

    private Account(AccountId id, string phone, DateTimeOffset now)
        : base(id)
    {
        Phone = phone;
        Status = AccountStatus.Active;
        RegisteredAt = now;
    }

    /// <summary>E.164 sem "+". Nulo depois da exclusão (RN-IDN-04).</summary>
    public string? Phone { get; private set; }

    public string? Name { get; private set; }

    public string? Email { get; private set; }

    public DateOnly? BirthDate { get; private set; }

    public string? Cpf { get; private set; }

    public AccountStatus Status { get; private set; }

    public string? BlockReason { get; private set; }

    public DateTimeOffset RegisteredAt { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    /// <summary>Permissões de operador MAWI (backoffice). Vazio para consumidores e lojistas.</summary>
    public IReadOnlyList<string> Permissions => _permissions;

    public bool IsActive => Status == AccountStatus.Active;

    /// <param name="id">Id fixo (só dados de demonstração); normalmente gerado.</param>
    public static Account Register(Phone phone, DateTimeOffset now, AccountId? id = null)
    {
        var account = new Account(id ?? AccountId.New(), phone.Value, now);
        account.Raise(new AccountCreated(account.Id));
        return account;
    }

    public Result UpdateProfile(string? name, string? email, DateOnly? birthDate, DateOnly today)
    {
        if (!IsActive)
        {
            return IdentityErrors.LoginUnavailable;
        }

        name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        email = string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();
        if (name is { Length: > NameMaxLength })
        {
            return IdentityErrors.InvalidName;
        }

        if (email is not null && (email.Length > EmailMaxLength || !email.Contains('@', StringComparison.Ordinal) || email.StartsWith('@') || email.EndsWith('@')))
        {
            return IdentityErrors.InvalidEmail;
        }

        if (birthDate is { } date && (date > today || date < today.AddYears(-120)))
        {
            return IdentityErrors.InvalidBirthDate;
        }

        Name = name;
        Email = email;
        BirthDate = birthDate;
        return Result.Success();
    }

    public void SetCpf(Cpf cpf) => Cpf = cpf.Value;

    public void GrantPermissions(IEnumerable<string> permissions)
    {
        foreach (var permission in permissions.Where(p => !_permissions.Contains(p)))
        {
            _permissions.Add(permission);
        }
    }

    public Result Block(string reason)
    {
        if (Status == AccountStatus.Deleted)
        {
            return IdentityErrors.AccountNotFound;
        }

        Status = AccountStatus.Blocked;
        BlockReason = reason.Trim();
        Raise(new AccountBlocked(Id, BlockReason));
        return Result.Success();
    }

    public Result Unblock()
    {
        if (Status != AccountStatus.Blocked)
        {
            return Result.Success();
        }

        Status = AccountStatus.Active;
        BlockReason = null;
        return Result.Success();
    }

    /// <summary>
    /// Exclusão a pedido do titular (LGPD): anonimiza os dados pessoais. Pedidos e registros de acesso continuam nos
    /// outros módulos pelo prazo legal, ligados só ao id (RN-IDN-04).
    /// </summary>
    public void Delete(DateTimeOffset now)
    {
        if (Status == AccountStatus.Deleted)
        {
            return;
        }

        Phone = null;
        Name = null;
        Email = null;
        BirthDate = null;
        Cpf = null;
        BlockReason = null;
        _permissions.Clear();
        Status = AccountStatus.Deleted;
        DeletedAt = now;
        Raise(new AccountDeleted(Id));
    }
}
