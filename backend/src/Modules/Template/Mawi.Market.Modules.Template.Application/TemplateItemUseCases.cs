using FluentValidation;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Application.Pagination;
using Mawi.Market.Modules.Template.Contracts;
using Mawi.Market.Modules.Template.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Template.Application;

public sealed record TemplateItemDto(Guid Id, string Name, long PriceCents);

/// <summary>Leituras (CQRS leve): projeções direto do banco, já filtradas pelo vendedor do contexto.</summary>
public interface ITemplateItemQueries
{
    Task<TemplateItemDto?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<PagedResult<TemplateItemDto>> ListAsync(string? search, PageRequest page, CancellationToken cancellationToken);
}

public sealed record GetTemplateItemQuery(Guid Id) : IQuery<TemplateItemDto>;

internal sealed class GetTemplateItemHandler(ITemplateItemQueries queries) : IQueryHandler<GetTemplateItemQuery, TemplateItemDto>
{
    public async Task<Result<TemplateItemDto>> Handle(GetTemplateItemQuery request, CancellationToken cancellationToken) =>
        await queries.GetAsync(request.Id, cancellationToken) is { } dto ? dto : TemplateItemErrors.NotFound;
}

public sealed record ListTemplateItemsQuery(string? Search, int Page = 1, int PageSize = 25) : IQuery<PagedResult<TemplateItemDto>>;

internal sealed class ListTemplateItemsHandler(ITemplateItemQueries queries) : IQueryHandler<ListTemplateItemsQuery, PagedResult<TemplateItemDto>>
{
    public async Task<Result<PagedResult<TemplateItemDto>>> Handle(ListTemplateItemsQuery request, CancellationToken cancellationToken) =>
        await queries.ListAsync(request.Search, new PageRequest(request.Page, request.PageSize), cancellationToken);
}

public sealed record CreateTemplateItemCommand(string Name, long PriceCents) : ICommand<Guid>;

internal sealed class CreateTemplateItemValidator : AbstractValidator<CreateTemplateItemCommand>
{
    public CreateTemplateItemValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Informe o nome.")
            .MaximumLength(TemplateItem.NameMaxLength).WithMessage($"Use até {TemplateItem.NameMaxLength} caracteres.");
        RuleFor(x => x.PriceCents).GreaterThanOrEqualTo(0).WithMessage("O preço não pode ser negativo.");
    }
}

internal sealed class CreateTemplateItemHandler(ITemplateItemRepository repository, ISellerContext seller)
    : ICommandHandler<CreateTemplateItemCommand, Guid>
{
    public async Task<Result<Guid>> Handle(CreateTemplateItemCommand request, CancellationToken cancellationToken)
    {
        if (await repository.NameExistsAsync(request.Name.Trim(), null, cancellationToken))
        {
            return TemplateItemErrors.NameDuplicated;
        }

        var created = TemplateItem.Create(seller.RequireSellerId(), request.Name, request.PriceCents);
        if (created.IsFailure)
        {
            return created.Error;
        }

        repository.Add(created.Value);
        await repository.SaveChangesAsync(cancellationToken);
        return created.Value.Id.Value;
    }
}

public sealed record UpdateTemplateItemCommand(Guid Id, string Name, long PriceCents) : ICommand;

internal sealed class UpdateTemplateItemValidator : AbstractValidator<UpdateTemplateItemCommand>
{
    public UpdateTemplateItemValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Informe o nome.")
            .MaximumLength(TemplateItem.NameMaxLength).WithMessage($"Use até {TemplateItem.NameMaxLength} caracteres.");
        RuleFor(x => x.PriceCents).GreaterThanOrEqualTo(0).WithMessage("O preço não pode ser negativo.");
    }
}

internal sealed class UpdateTemplateItemHandler(ITemplateItemRepository repository) : ICommandHandler<UpdateTemplateItemCommand>
{
    public async Task<Result> Handle(UpdateTemplateItemCommand request, CancellationToken cancellationToken)
    {
        var id = new TemplateItemId(request.Id);
        var item = await repository.GetAsync(id, cancellationToken);
        if (item is null)
        {
            return TemplateItemErrors.NotFound;
        }

        if (await repository.NameExistsAsync(request.Name.Trim(), id, cancellationToken))
        {
            return TemplateItemErrors.NameDuplicated;
        }

        var result = item.Update(request.Name, request.PriceCents);
        if (result.IsFailure)
        {
            return result;
        }

        await repository.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record DeleteTemplateItemCommand(Guid Id) : ICommand;

internal sealed class DeleteTemplateItemHandler(ITemplateItemRepository repository) : ICommandHandler<DeleteTemplateItemCommand>
{
    public async Task<Result> Handle(DeleteTemplateItemCommand request, CancellationToken cancellationToken)
    {
        var item = await repository.GetAsync(new TemplateItemId(request.Id), cancellationToken);
        if (item is null)
        {
            return TemplateItemErrors.NotFound;
        }

        repository.Remove(item);
        await repository.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>Evento de domínio → evento de integração (gravado no Outbox na mesma transação).</summary>
internal sealed class PublishTemplateItemCreated(IEventBus bus) : IDomainEventHandler<TemplateItemCreated>
{
    public Task Handle(TemplateItemCreated domainEvent, CancellationToken cancellationToken)
    {
        bus.Publish(new TemplateItemCreatedIntegrationEvent(domainEvent.SellerId, domainEvent.ItemId.Value, domainEvent.Name));
        return Task.CompletedTask;
    }
}
