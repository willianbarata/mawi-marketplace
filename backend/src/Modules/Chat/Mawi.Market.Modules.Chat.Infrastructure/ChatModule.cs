using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Mawi.Market.Application;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Chat.Application;
using Mawi.Market.Modules.Chat.Contracts;
using Mawi.Market.Modules.Chat.Infrastructure.Persistence;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Modules;

namespace Mawi.Market.Modules.Chat.Infrastructure;

/// <summary>Módulo Chat do Desapega: conversas, propostas, alertas de segurança e SignalR (SPEC-CHT-001).</summary>
public sealed class ChatModule : IModule, IModuleMigrator
{
    public string Code => ChatModuleInfo.Code;

    public bool IsCore => false;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<ChatDbContext>(
            ChatModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);

        var options = configuration.GetSection(ChatOptions.Section).Get<ChatOptions>() ?? new ChatOptions();
        services.AddSingleton(options);
        services.AddScoped<IChatStore, ChatStore>();
        services.AddScoped<IChatGroupAuthorizer, ChatGroupAuthorizer>();
        services.AddHandlersFromAssembly(typeof(ChatOptions).Assembly);

        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<ChatDbContext>>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        var chat = api.MapGroup("/me/chat/conversations").WithTags("Chat").RequireAuthorization();

        chat.MapGet("", async (IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ListMyConversationsQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<ConversationSummaryDto>>()
            .WithName("ListMyConversations");

        chat.MapPost("", async (OpenConversationBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new OpenConversationCommand(body.ListingId, body.InitialMessage), ct)).ToCreated(c => $"/api/v1/me/chat/conversations/{c.Id}"))
            .Produces<ConversationDetailDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("OpenConversation");

        chat.MapGet("/{id:guid}", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new GetConversationDetailQuery(id), ct)).ToHttp())
            .Produces<ConversationDetailDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetConversation");

        chat.MapPost("/{id:guid}/messages", async (Guid id, SendChatMessageBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new SendChatMessageCommand(id, body.Kind ?? "text", body.Body, body.LocationLabel, body.Latitude, body.Longitude, body.OfferPriceCents), ct)).ToCreated(m => $"/api/v1/me/chat/conversations/{id}/messages/{m.Id}"))
            .Produces<ChatMessageDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("SendChatMessage");

        chat.MapPost("/{id:guid}/photos", async (Guid id, IFormFile file, string? caption, IDispatcher d, CancellationToken ct) =>
            {
                await using var ms = new MemoryStream();
                await file.CopyToAsync(ms, ct);
                return (await d.Send(new UploadChatPhotoCommand(id, ms.ToArray(), caption), ct)).ToCreated(m => $"/api/v1/me/chat/conversations/{id}/photos/{m.Id}");
            })
            .DisableAntiforgery()
            .Produces<ChatMessageDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("UploadChatPhoto");

        chat.MapGet("/{id:guid}/photos/{messageId:guid}", async (Guid id, Guid messageId, IDispatcher d, CancellationToken ct) =>
            {
                var res = await d.Send(new DownloadChatPhotoQuery(id, messageId), ct);
                return res.IsSuccess ? Results.File(res.Value.Bytes, res.Value.ContentType) : ResultExtensions.Problem(res.Error);
            })
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("DownloadChatPhoto");

        chat.MapPost("/{id:guid}/offers/{messageId:guid}/respond", async (Guid id, Guid messageId, RespondOfferBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new RespondOfferCommand(id, messageId, body.Accept), ct)).ToHttp())
            .Produces<ChatMessageDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("RespondChatOffer");

        chat.MapPost("/{id:guid}/read", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new MarkConversationReadCommand(id), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("MarkConversationRead");

        chat.MapPost("/{id:guid}/block", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new BlockConversationCommand(id, true), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("BlockConversation");

        chat.MapPost("/{id:guid}/unblock", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new BlockConversationCommand(id, false), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("UnblockConversation");

        chat.MapPost("/{id:guid}/mark-sold", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new MarkSoldInChatCommand(id), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("MarkSoldInChat");

        chat.MapDelete("/{id:guid}", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new DeleteConversationCommand(id), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("DeleteConversation");
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        await services.GetRequiredService<ChatDbContext>().Database.MigrateAsync(cancellationToken);
}

public sealed record OpenConversationBody(Guid ListingId, string? InitialMessage);

public sealed record SendChatMessageBody(
    string? Kind,
    string? Body,
    string? LocationLabel,
    double? Latitude,
    double? Longitude,
    long? OfferPriceCents);

public sealed record RespondOfferBody(bool Accept);
