using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Mawi.Market.Application;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Modules.Taxonomy.Application;
using Mawi.Market.Modules.Taxonomy.Contracts;
using Mawi.Market.Modules.Taxonomy.Domain;
using Mawi.Market.Modules.Taxonomy.Infrastructure.Persistence;
using Mawi.Market.Web;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Modules;

namespace Mawi.Market.Modules.Taxonomy.Infrastructure;

/// <summary>Árvore de categorias e regras (SPEC-TAX-001).</summary>
public sealed class TaxonomyModule : IModule, IModuleMigrator
{
    public string Code => TaxonomyModuleInfo.Code;

    public bool IsCore => true;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<TaxonomyDbContext>(
            TaxonomyModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);
        services.AddScoped<ITaxonomyStore, TaxonomyStore>();
        services.AddScoped<ICategoryDirectory, CategoryDirectory>();
        services.AddHandlersFromAssembly(typeof(ITaxonomyStore).Assembly);
        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<TaxonomyDbContext>>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        api.MapGet("/public/categories", async (string vertical, IDispatcher dispatcher, HttpContext http, CancellationToken ct) =>
            {
                http.Response.Headers.CacheControl = "public, max-age=300";
                return (await dispatcher.Send(new GetCategoryTreeQuery(vertical), ct)).ToHttp();
            })
            .WithTags("Public")
            .AllowAnonymous()
            .RequireRateLimiting(WebComposition.PublicRateLimit)
            .Produces<IReadOnlyList<CategoryNodeDto>>()
            .ProducesValidationProblem()
            .WithName("GetCategoryTree");

        var admin = api.MapGroup("/admin/categories").WithTags("Backoffice").RequirePermission(TaxonomyPermissions.Manage);

        admin.MapGet("/", async (string vertical, IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new ListCategoriesQuery(vertical), ct)).ToHttp())
            .Produces<IReadOnlyList<AdminCategoryDto>>()
            .WithName("ListCategories");

        admin.MapPost("/", async (CreateCategoryCommand body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(body, ct)).ToCreated(c => $"/api/v1/admin/categories/{c.Id}"))
            .Produces<AdminCategoryRefDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("CreateCategory");

        admin.MapPatch("/{id:guid}", async (Guid id, CategoryDetailsRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new UpdateCategoryCommand(id, body.Name, body.Slug, body.Icon), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .WithName("UpdateCategory");

        admin.MapPost("/{id:guid}/move", async (Guid id, MoveCategoryRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new MoveCategoryCommand(id, body.ParentId, body.Position), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .WithName("MoveCategory");

        admin.MapPut("/{id:guid}/rules", async (Guid id, RulesDto body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new SetCategoryRulesCommand(id, body), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .WithName("SetCategoryRules");

        admin.MapPut("/{id:guid}/attributes", async (Guid id, AttributesRequest body, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new SetCategoryAttributesCommand(id, body.Attributes), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .WithName("SetCategoryAttributes");

        admin.MapPost("/{id:guid}/hide", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new SetCategoryVisibilityCommand(id, true), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("HideCategory");

        admin.MapPost("/{id:guid}/show", async (Guid id, IDispatcher dispatcher, CancellationToken ct) =>
                (await dispatcher.Send(new SetCategoryVisibilityCommand(id, false), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("ShowCategory");

        admin.MapDelete("/{id:guid}", async (Guid id, IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new DeleteCategoryCommand(id), ct)).ToHttp())
            .Produces<DeleteCategoryResultDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("DeleteCategory");

        admin.MapGet("/{id:guid}/history", async (Guid id, IDispatcher dispatcher, CancellationToken ct) => (await dispatcher.Send(new GetCategoryHistoryQuery(id), ct)).ToHttp())
            .Produces<IReadOnlyList<CategoryChangeDto>>()
            .WithName("GetCategoryHistory");
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<TaxonomyDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
        await DeliveryTree.EnsureAsync(db, cancellationToken);
        await StoresTree.EnsureAsync(db, cancellationToken);
        await ClassifiedsTree.EnsureAsync(db, cancellationToken);
    }
}

public sealed record CategoryDetailsRequest(string Name, string? Slug, string? Icon);

public sealed record MoveCategoryRequest(Guid? ParentId, int Position);

public sealed record AttributesRequest(IReadOnlyList<AttributeDto> Attributes);

/// <summary>Árvore inicial da Entrega para o piloto (SPEC-TAX-001 §9, proposta): criada uma vez, se a vertical estiver vazia.</summary>
internal static class DeliveryTree
{
    private sealed record Node(string Name, string Icon, CategoryRules? Rules = null, CategoryAttribute[]? Attributes = null, Node[]? Children = null, bool Hidden = false);

    private static readonly Node[] Tree =
    [
        new("Restaurantes", "restaurant", Children:
        [
            new("Pizza", "local_pizza"), new("Lanches", "lunch_dining"), new("Japonesa", "ramen_dining"),
            new("Brasileira", "rice_bowl"), new("Açaí e sorvete", "icecream"), new("Doces", "cake"),
        ]),
        new("Água e gás", "water_drop", Children:
        [
            new("Água mineral", "water", Attributes:
            [
                new("volume", "Volume", AttributeTypes.List, ["1,5 L", "5 L", "10 L", "20 L"], true),
                new("com_vasilhame", "Com vasilhame", AttributeTypes.Boolean, [], true),
            ]),
            new("Gás de cozinha", "propane_tank", new CategoryRules([LicenseTypes.AnpGlpReseller], null, false, null),
            [
                new("botijao", "Botijão", AttributeTypes.List, ["P13", "P20", "P45"], true),
                new("troca", "Troca do vasilhame", AttributeTypes.Boolean, [], true),
            ]),
        ]),
        // Bebidas alcoólicas entram na F7 (idade e documento na entrega): criada oculta, com 18+ e janela de venda.
        new("Bebidas", "local_bar", new CategoryRules([], 18, false, new SaleWindow(new TimeOnly(8, 0), new TimeOnly(23, 0))), Hidden: true),
    ];

    public static async Task EnsureAsync(TaxonomyDbContext db, CancellationToken cancellationToken)
    {
        if (await db.Categories.AnyAsync(c => c.Vertical == Verticals.Delivery, cancellationToken))
        {
            return;
        }

        void Add(Node node, Category? parent, int position)
        {
            var category = Category.Create(Verticals.Delivery, parent, node.Name, null, node.Icon, position, node.Rules ?? CategoryRules.None, LicenseTypes.All).Value;
            if (node.Attributes is { } attributes)
            {
                category.SetAttributes(attributes, new HashSet<string>());
            }

            if (node.Hidden)
            {
                category.Hide();
            }

            db.Categories.Add(category);
            for (var i = 0; i < (node.Children?.Length ?? 0); i++)
            {
                Add(node.Children![i], category, i);
            }
        }

        for (var i = 0; i < Tree.Length; i++)
        {
            Add(Tree[i], null, i);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>Árvore inicial de Lojas (varejo, SPEC-CAT-002 / docs/31 §1): criada uma vez, se a vertical estiver vazia.</summary>
internal static class StoresTree
{
    private sealed record Node(string Name, string Icon, CategoryRules? Rules = null, CategoryAttribute[]? Attributes = null, Node[]? Children = null);

    private static readonly Node[] Tree =
    [
        new("Moda e Acessórios", "checkroom", Children:
        [
            new("Roupas", "styler"),
            new("Calçados", "steps"),
            new("Acessórios", "watch"),
        ]),
        new("Casa e Construção", "home", Children:
        [
            new("Utilidades domésticas", "kitchen"),
            new("Eletroportáteis", "blender"),
            new("Ferramentas", "build"),
        ]),
        new("Eletrônicos e Informática", "devices", Children:
        [
            new("Celulares e Acessórios", "smartphone"),
            new("Informática", "computer"),
        ]),
        new("Beleza e Perfumaria", "spa"),
        new("Pet Shop", "pets"),
        new("Papelaria e Brinquedos", "toys"),
        new("Esportes e Lazer", "sports_soccer"),
    ];

    public static async Task EnsureAsync(TaxonomyDbContext db, CancellationToken cancellationToken)
    {
        if (await db.Categories.AnyAsync(c => c.Vertical == Verticals.Stores, cancellationToken))
        {
            return;
        }

        void Add(Node node, Category? parent, int position)
        {
            var category = Category.Create(Verticals.Stores, parent, node.Name, null, node.Icon, position, node.Rules ?? CategoryRules.None, LicenseTypes.All).Value;
            if (node.Attributes is { } attributes)
            {
                category.SetAttributes(attributes, new HashSet<string>());
            }

            db.Categories.Add(category);
            for (var i = 0; i < (node.Children?.Length ?? 0); i++)
            {
                Add(node.Children![i], category, i);
            }
        }

        for (var i = 0; i < Tree.Length; i++)
        {
            Add(Tree[i], null, i);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>Árvore inicial do Desapega (classificados, SPEC-CLS-001 / docs/30 §1): criada uma vez, se a vertical estiver vazia.</summary>
internal static class ClassifiedsTree
{
    private sealed record Node(string Name, string Icon, CategoryRules? Rules = null, CategoryAttribute[]? Attributes = null, Node[]? Children = null);

    private static readonly Node[] Tree =
    [
        new("Celulares e eletrônicos", "smartphone", Attributes:
        [
            new("marca", "Marca", AttributeTypes.Text, [], true),
            new("armazenamento", "Armazenamento", AttributeTypes.List, ["32 GB", "64 GB", "128 GB", "256 GB", "512 GB", "Outro"], false),
        ], Children:
        [
            new("Celulares", "phone_android"),
            new("Informática e games", "computer"),
            new("Áudio, TV e foto", "tv"),
        ]),
        new("Veículos", "directions_car", Attributes:
        [
            new("marca", "Marca", AttributeTypes.Text, [], true),
            new("ano", "Ano", AttributeTypes.Number, [], true),
            new("combustivel", "Combustível", AttributeTypes.List, ["Flex", "Gasolina", "Etanol", "Diesel", "Elétrico", "Híbrido"], false),
        ], Children:
        [
            new("Carros", "directions_car"),
            new("Motos", "two_wheeler"),
            new("Peças e acessórios", "build"),
        ]),
        new("Imóveis", "home_work", Attributes:
        [
            new("finalidade", "Finalidade", AttributeTypes.List, ["Venda", "Aluguel"], true),
            new("quartos", "Quartos", AttributeTypes.Number, [], false),
        ], Children:
        [
            new("Casas", "house"),
            new("Apartamentos", "apartment"),
            new("Terrenos e lotes", "landscape"),
        ]),
        new("Casa e móveis", "chair", Children:
        [
            new("Móveis", "weekend"),
            new("Eletrodomésticos", "kitchen"),
            new("Decoração e jardim", "yard"),
        ]),
        new("Moda e beleza", "checkroom"),
        new("Infantil", "child_friendly"),
        new("Esportes e lazer", "sports_soccer"),
        new("Agro e indústria", "agriculture"),
        new("Animais (acessórios e serviços)", "pets"),
        new("Serviços", "handyman", Attributes:
        [
            new("atende_domicilio", "Atende em domicílio", AttributeTypes.Boolean, [], false),
        ]),
        // Categoria proibida explícita (docs/03 §5.6, RN-CLS-07): recusada automaticamente na publicação.
        new("Itens proibidos (armas e munições)", "block", new CategoryRules([], null, Prohibited: true, null)),
    ];

    public static async Task EnsureAsync(TaxonomyDbContext db, CancellationToken cancellationToken)
    {
        if (await db.Categories.AnyAsync(c => c.Vertical == Verticals.Classifieds, cancellationToken))
        {
            return;
        }

        void Add(Node node, Category? parent, int position)
        {
            var category = Category.Create(Verticals.Classifieds, parent, node.Name, null, node.Icon, position, node.Rules ?? CategoryRules.None, LicenseTypes.All).Value;
            if (node.Attributes is { } attributes)
            {
                category.SetAttributes(attributes, new HashSet<string>());
            }

            db.Categories.Add(category);
            for (var i = 0; i < (node.Children?.Length ?? 0); i++)
            {
                Add(node.Children![i], category, i);
            }
        }

        for (var i = 0; i < Tree.Length; i++)
        {
            Add(Tree[i], null, i);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
