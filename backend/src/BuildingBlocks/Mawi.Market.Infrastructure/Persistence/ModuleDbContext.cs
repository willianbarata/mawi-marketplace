using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Infrastructure.Persistence;

/// <summary>
/// DbContext base de cada módulo (um schema por módulo).
/// Aplica: filtro global e trava de gravação por vendedor (<see cref="IOwnedBySeller"/>), colunas de auditoria,
/// concorrência otimista (xmin), eventos de domínio e Outbox de eventos de integração.
/// </summary>
public abstract class ModuleDbContext : DbContext
{
    public const string CreatedAt = "created_at";
    public const string CreatedBy = "created_by";
    public const string UpdatedAt = "updated_at";
    public const string UpdatedBy = "updated_by";

    private readonly IServiceProvider _services;
    private readonly ISellerContext _sellerContext;

    protected ModuleDbContext(DbContextOptions options, IServiceProvider services)
        : base(options)
    {
        _services = services;
        _sellerContext = services.GetRequiredService<ISellerContext>();
    }

    /// <summary>Schema PostgreSQL do módulo (ex.: "catalog").</summary>
    public abstract string Schema { get; }

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<OutboxConsumer> OutboxConsumers => Set<OutboxConsumer>();

    // Avaliado por consulta (o EF parametriza membros do contexto no filtro global).
    internal Guid? CurrentSellerId => _sellerContext.SellerId;

    public override int SaveChanges(bool acceptAllChangesOnSuccess) =>
        SaveChangesAsync(acceptAllChangesOnSuccess).GetAwaiter().GetResult();

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        await DispatchDomainEventsAsync(cancellationToken);
        ApplyOwnershipAndAuditRules();
        var wroteOutbox = WriteOutbox();
        var saved = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        if (wroteOutbox)
        {
            _services.GetService<OutboxNotifier>()?.Notify(GetType());
        }

        return saved;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        BeforeConfigurations(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(GetType().Assembly, IsConfigurationForThisContext);
        ConfigureOutbox(modelBuilder);
        ConfigureConventions(modelBuilder);
    }

    /// <summary>Gancho para ignorar tipos de valor guardados em jsonb antes que as convenções os tratem como entidades.</summary>
    protected virtual void BeforeConfigurations(ModelBuilder modelBuilder)
    {
    }

    /// <summary>Permite que um assembly com vários contextos filtre suas configurações.</summary>
    protected virtual bool IsConfigurationForThisContext(Type configurationType) => true;

    private static void ConfigureOutbox(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OutboxMessage>(b =>
        {
            b.ToTable("outbox_messages");
            b.HasKey(x => x.Id);
            b.Property(x => x.Type).HasMaxLength(500);
            b.Property(x => x.Payload).HasColumnType("jsonb");
            b.HasIndex(x => new { x.ProcessedAt, x.NextAttemptAt });
        });

        modelBuilder.Entity<OutboxConsumer>(b =>
        {
            b.ToTable("outbox_consumers");
            b.HasKey(x => new { x.MessageId, x.Handler });
            b.Property(x => x.Handler).HasMaxLength(300);
        });
    }

    private void ConfigureConventions(ModelBuilder modelBuilder)
    {
        // IDs gerados pela aplicação (UUID v7): o EF nunca deve tratar uma chave preenchida como registro existente.
        foreach (var key in modelBuilder.Model.GetEntityTypes().Select(e => e.FindPrimaryKey()).Where(k => k is not null))
        {
            foreach (var property in key!.Properties.Where(p => p.ClrType == typeof(Guid)))
            {
                property.ValueGenerated = Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never;
            }
        }

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(e => !e.IsOwned() && e.BaseType is null).ToList())
        {
            var clrType = entityType.ClrType;
            if (!IsAggregateRoot(clrType))
            {
                continue;
            }

            var builder = modelBuilder.Entity(clrType);

            if (typeof(IOwnedBySeller).IsAssignableFrom(clrType))
            {
                // Filtro global: e => (Guid?)e.SellerId == this.CurrentSellerId (sem vendedor no contexto → nenhuma linha).
                var parameter = Expression.Parameter(clrType, "e");
                var seller = Expression.Convert(Expression.Property(parameter, nameof(IOwnedBySeller.SellerId)), typeof(Guid?));
                var current = Expression.Property(Expression.Constant(this), nameof(CurrentSellerId));
                builder.HasQueryFilter(Expression.Lambda(Expression.Equal(seller, current), parameter));
                builder.HasIndex(nameof(IOwnedBySeller.SellerId));
            }

            builder.Property<DateTimeOffset>(CreatedAt);
            builder.Property<Guid?>(CreatedBy);
            builder.Property<DateTimeOffset?>(UpdatedAt);
            builder.Property<Guid?>(UpdatedBy);

            // Concorrência otimista pela coluna de sistema xmin do PostgreSQL.
            builder.Property<uint>("xmin").HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
        }
    }

    private static bool IsAggregateRoot(Type type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(AggregateRoot<>))
            {
                return true;
            }
        }

        return false;
    }

    private void ApplyOwnershipAndAuditRules()
    {
        var clock = _services.GetService<IClock>() ?? new SystemClock();
        var userId = _services.GetService<ICurrentUser>()?.UserId;
        var now = clock.UtcNow;

        foreach (var entry in ChangeTracker.Entries<IOwnedBySeller>())
        {
            if (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            {
                var current = _sellerContext.SellerId
                    ?? throw new InvalidOperationException("Não é permitido gravar recurso de vendedor sem vendedor no contexto.");

                if (entry.Entity.SellerId != current)
                {
                    throw new InvalidOperationException(
                        $"Tentativa de gravar {entry.Metadata.ClrType.Name} de outro vendedor. Operação bloqueada.");
                }
            }
        }

        foreach (var entry in ChangeTracker.Entries().Where(e => e.Metadata.FindProperty(CreatedAt) is not null))
        {
            if (entry.State == EntityState.Added)
            {
                entry.Property(CreatedAt).CurrentValue = now;
                entry.Property(CreatedBy).CurrentValue = userId;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Property(UpdatedAt).CurrentValue = now;
                entry.Property(UpdatedBy).CurrentValue = userId;
            }
        }
    }

    private async Task DispatchDomainEventsAsync(CancellationToken cancellationToken)
    {
        // Handlers podem gerar novos eventos; processa até estabilizar (limite contra loops).
        for (var round = 0; round < 10; round++)
        {
            var aggregates = ChangeTracker.Entries<IHasDomainEvents>()
                .Select(e => e.Entity)
                .Where(e => e.DomainEvents.Count > 0)
                .ToList();

            if (aggregates.Count == 0)
            {
                return;
            }

            var events = aggregates.SelectMany(a => a.DomainEvents).ToList();
            aggregates.ForEach(a => a.ClearDomainEvents());

            foreach (var domainEvent in events)
            {
                var handlerType = typeof(IDomainEventHandler<>).MakeGenericType(domainEvent.GetType());
                foreach (var handler in _services.GetServices(handlerType))
                {
                    var method = handlerType.GetMethod(nameof(IDomainEventHandler<IDomainEvent>.Handle))!;
                    await (Task)method.Invoke(handler, [domainEvent, cancellationToken])!;
                }
            }
        }

        throw new InvalidOperationException("Eventos de domínio em ciclo (mais de 10 rodadas).");
    }

    private bool WriteOutbox()
    {
        if (_services.GetService<IEventBus>() is not EventBus bus)
        {
            return false;
        }

        var events = bus.Drain();
        foreach (var integrationEvent in events)
        {
            OutboxMessages.Add(new OutboxMessage
            {
                Id = integrationEvent.EventId,
                SellerId = integrationEvent.SellerId,
                Type = EventSerializer.TypeName(integrationEvent.GetType()),
                Payload = EventSerializer.Serialize(integrationEvent),
                OccurredAt = integrationEvent.OccurredAt,
            });
        }

        return events.Count > 0;
    }
}
