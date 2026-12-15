using System.Text.Json;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Application.Pagination;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Audit.Domain;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Mawi.Market.SharedKernel.ValueObjects;

namespace Mawi.Market.Modules.Audit.Application;

/// <summary>Leitura e gravação do schema audit. Não há atualização nem exclusão (RN-AUD-03).</summary>
public interface IAuditStore
{
    Task<PagedResult<AccessLog>> SearchAccessLogsAsync(Guid accountId, DateTimeOffset from, DateTimeOffset to, PageRequest page, CancellationToken cancellationToken);

    Task<PagedResult<AuditEntry>> ListEntriesAsync(Guid? sellerId, Guid? entityId, PageRequest page, CancellationToken cancellationToken);

    Task<bool> EntryExistsAsync(Guid id, CancellationToken cancellationToken);

    void Add(AuditEntry entry);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public static class AuditErrors
{
    public static readonly Error AccountNotFound = Error.NotFound("audit.account_not_found", "Nenhuma conta com esse identificador ou telefone.");
    public static readonly Error FilterRequired = Error.Validation("audit.filter_required", "Informe a loja ou o registro.");
    public static readonly Error InvalidRange = Error.Validation("audit.range_invalid", "O fim do período deve ser depois do início.");
    public static readonly Error OwnerOnly = Error.Forbidden("audit.owner_only", "Só o dono da loja vê a atividade da equipe.");
}

public sealed record AccessLogDto(DateTimeOffset OccurredAt, string? IpAddress, int? Port, string? DeviceId, string? UserAgent, string Action);

public sealed record AuditEntryDto(
    Guid Id,
    DateTimeOffset OccurredAt,
    Guid? ActorId,
    string? ActorName,
    string EntityType,
    Guid EntityId,
    string Action,
    IReadOnlyDictionary<string, string?>? Before,
    IReadOnlyDictionary<string, string?>? After);

internal static class AuditJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string? Write(IReadOnlyDictionary<string, string?>? values) => values is null || values.Count == 0 ? null : JsonSerializer.Serialize(values, Options);

    public static IReadOnlyDictionary<string, string?>? Read(string? json) =>
        json is null ? null : JsonSerializer.Deserialize<Dictionary<string, string?>>(json, Options);

    public static async Task<IReadOnlyList<AuditEntryDto>> ToDtosAsync(IReadOnlyList<AuditEntry> entries, IAccountDirectory accounts, CancellationToken cancellationToken)
    {
        var actorIds = entries.Where(e => e.ActorId is not null).Select(e => e.ActorId!.Value).Distinct().ToList();
        var names = (await accounts.GetSummariesAsync(actorIds, cancellationToken)).ToDictionary(a => a.AccountId, a => a.Name ?? a.MaskedPhone);
        return entries.Select(e => new AuditEntryDto(
                e.Id,
                e.OccurredAt,
                e.ActorId,
                e.ActorId is { } id ? names.GetValueOrDefault(id) : null,
                e.EntityType,
                e.EntityId,
                e.Action,
                Read(e.Before),
                Read(e.After)))
            .ToList();
    }
}

/// <summary>
/// Registros de acesso de uma conta (RN-AUD-04): só com <c>audit.legal</c>, e a própria consulta entra na trilha.
/// <paramref name="Account"/> aceita o id da conta ou o telefone.
/// </summary>
public sealed record SearchAccessLogsQuery(string Account, DateTimeOffset? From, DateTimeOffset? To, int Page = 1, int PageSize = 50) : IQuery<PagedResult<AccessLogDto>>;

internal sealed class SearchAccessLogsHandler(IAuditStore store, IAccountDirectory accounts, ICurrentUser user, IClock clock)
    : IQueryHandler<SearchAccessLogsQuery, PagedResult<AccessLogDto>>
{
    public async Task<Result<PagedResult<AccessLogDto>>> Handle(SearchAccessLogsQuery request, CancellationToken cancellationToken)
    {
        Guid? accountId = Guid.TryParse(request.Account, out var id) ? id : null;
        if (accountId is null && Phone.Create(request.Account) is { IsSuccess: true } phone)
        {
            accountId = await accounts.FindByPhoneAsync(phone.Value.Value, cancellationToken);
        }

        if (accountId is not { } account)
        {
            return AuditErrors.AccountNotFound;
        }

        var now = clock.UtcNow;
        var from = request.From ?? AccessLog.RetentionCutoff(now);
        var to = request.To ?? now;
        if (to <= from)
        {
            return AuditErrors.InvalidRange;
        }

        var page = await store.SearchAccessLogsAsync(account, from, to, new PageRequest(request.Page, request.PageSize), cancellationToken);

        store.Add(AuditEntry.Create(
            Guid.CreateVersion7(),
            null,
            user.UserId,
            "account",
            account,
            "access_logs.searched",
            null,
            AuditJson.Write(new Dictionary<string, string?> { ["from"] = from.ToString("O"), ["to"] = to.ToString("O"), ["results"] = page.TotalCount.ToString(System.Globalization.CultureInfo.InvariantCulture) }),
            now));
        await store.SaveChangesAsync(cancellationToken);

        return new PagedResult<AccessLogDto>(
            page.Items.Select(l => new AccessLogDto(l.OccurredAt, l.IpAddress, l.Port, l.DeviceId, l.UserAgent, l.Action)).ToList(),
            page.Page,
            page.PageSize,
            page.TotalCount);
    }
}

/// <summary>Trilha por loja ou por registro (backoffice, <c>audit.read</c>).</summary>
public sealed record ListAuditTrailQuery(Guid? SellerId, Guid? EntityId, int Page = 1, int PageSize = 50) : IQuery<PagedResult<AuditEntryDto>>;

internal sealed class ListAuditTrailHandler(IAuditStore store, IAccountDirectory accounts) : IQueryHandler<ListAuditTrailQuery, PagedResult<AuditEntryDto>>
{
    public async Task<Result<PagedResult<AuditEntryDto>>> Handle(ListAuditTrailQuery request, CancellationToken cancellationToken)
    {
        if (request.SellerId is null && request.EntityId is null)
        {
            return AuditErrors.FilterRequired;
        }

        var page = await store.ListEntriesAsync(request.SellerId, request.EntityId, new PageRequest(request.Page, request.PageSize), cancellationToken);
        return new PagedResult<AuditEntryDto>(await AuditJson.ToDtosAsync(page.Items, accounts, cancellationToken), page.Page, page.PageSize, page.TotalCount);
    }
}

/// <summary>"Atividade da equipe" no Portal do Parceiro: só o dono, só a própria loja (RN-AUD-05, CA-AUD-04).</summary>
public sealed record ListMySellerAuditTrailQuery(int Page = 1, int PageSize = 50) : IQuery<PagedResult<AuditEntryDto>>;

internal sealed class ListMySellerAuditTrailHandler(IAuditStore store, IAccountDirectory accounts, ISellerDirectory sellers, ISellerContext context, ICurrentUser user)
    : IQueryHandler<ListMySellerAuditTrailQuery, PagedResult<AuditEntryDto>>
{
    public async Task<Result<PagedResult<AuditEntryDto>>> Handle(ListMySellerAuditTrailQuery request, CancellationToken cancellationToken)
    {
        if (context.SellerId is not { } sellerId || user.UserId is not { } accountId || !await sellers.IsOwnerAsync(sellerId, accountId, cancellationToken))
        {
            return AuditErrors.OwnerOnly;
        }

        var page = await store.ListEntriesAsync(sellerId, null, new PageRequest(request.Page, request.PageSize), cancellationToken);
        return new PagedResult<AuditEntryDto>(await AuditJson.ToDtosAsync(page.Items, accounts, cancellationToken), page.Page, page.PageSize, page.TotalCount);
    }
}

/// <summary>Grava a entrada vinda do Outbox de outro módulo. Idempotente: a entrada usa o id do evento.</summary>
internal sealed class RecordAuditEntry(IAuditStore store) : IIntegrationEventHandler<AuditRecordedIntegrationEvent>
{
    public async Task Handle(AuditRecordedIntegrationEvent integrationEvent, CancellationToken cancellationToken)
    {
        if (await store.EntryExistsAsync(integrationEvent.EventId, cancellationToken))
        {
            return;
        }

        store.Add(AuditEntry.Create(
            integrationEvent.EventId,
            integrationEvent.SellerId,
            integrationEvent.ActorId,
            integrationEvent.EntityType,
            integrationEvent.EntityId,
            integrationEvent.Action,
            AuditJson.Write(integrationEvent.Before),
            AuditJson.Write(integrationEvent.After),
            integrationEvent.OccurredAt));
        await store.SaveChangesAsync(cancellationToken);
    }
}
