using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Identity.Domain;

namespace Mawi.Market.Modules.Identity.Infrastructure.Persistence;

/// <summary>Schema "identity": único lugar com telefone, e-mail e CPF (SPEC-IDN-001 §6.4).</summary>
public sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services), IIdentityUnitOfWork
{
    public override string Schema => IdentityModuleInfo.Schema;

    public DbSet<Account> Accounts => Set<Account>();

    public DbSet<OtpChallenge> OtpChallenges => Set<OtpChallenge>();

    public DbSet<Session> Sessions => Set<Session>();

    Task IIdentityUnitOfWork.SaveChangesAsync(CancellationToken cancellationToken) => SaveChangesAsync(cancellationToken);
}

internal sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> builder)
    {
        builder.ToTable("accounts");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasConversion(id => id.Value, value => new AccountId(value));
        builder.Property(x => x.Phone).HasMaxLength(13);
        builder.Property(x => x.Name).HasMaxLength(Account.NameMaxLength);
        builder.Property(x => x.Email).HasMaxLength(Account.EmailMaxLength);
        builder.Property(x => x.Cpf).HasMaxLength(11);
        builder.Property(x => x.BlockReason).HasMaxLength(500);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.PrimitiveCollection(x => x.Permissions).HasField("_permissions").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(x => x.Phone).IsUnique().HasFilter("phone IS NOT NULL");
        builder.HasIndex(x => x.Cpf).IsUnique().HasFilter("cpf IS NOT NULL");
    }
}

internal sealed class OtpChallengeConfiguration : IEntityTypeConfiguration<OtpChallenge>
{
    public void Configure(EntityTypeBuilder<OtpChallenge> builder)
    {
        builder.ToTable("otp_challenges");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasConversion(id => id.Value, value => new OtpChallengeId(value));
        builder.Property(x => x.Phone).HasMaxLength(13).IsRequired();
        builder.Property(x => x.CodeHash).HasMaxLength(100).IsRequired();
        builder.Property(x => x.Channel).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.IpAddress).HasMaxLength(45);
        builder.HasIndex(x => new { x.Phone, x.IssuedAt });
        builder.HasIndex(x => new { x.IpAddress, x.IssuedAt });
    }
}

internal sealed class SessionConfiguration : IEntityTypeConfiguration<Session>
{
    public void Configure(EntityTypeBuilder<Session> builder)
    {
        builder.ToTable("sessions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasConversion(id => id.Value, value => new SessionId(value));
        builder.Property(x => x.AccountId).HasConversion(id => id.Value, value => new AccountId(value));
        builder.Property(x => x.App).HasMaxLength(20).IsRequired();
        builder.Property(x => x.DeviceId).HasMaxLength(100).IsRequired();
        builder.Property(x => x.DeviceName).HasMaxLength(Session.DeviceNameMaxLength);
        builder.Property(x => x.Platform).HasMaxLength(20);
        builder.Property(x => x.IpAddress).HasMaxLength(45);
        builder.Property(x => x.RefreshTokenHash).HasMaxLength(100).IsRequired();
        builder.HasIndex(x => x.AccountId);
    }
}

internal sealed class AccountRepository(IdentityDbContext db) : IAccountRepository
{
    public Task<Account?> GetAsync(AccountId id, CancellationToken cancellationToken) =>
        db.Accounts.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<Account?> FindByPhoneAsync(string phone, CancellationToken cancellationToken) =>
        db.Accounts.SingleOrDefaultAsync(x => x.Phone == phone, cancellationToken);

    public async Task<AccountId?> FindIdByCpfAsync(string cpf, CancellationToken cancellationToken) =>
        await db.Accounts.Where(x => x.Cpf == cpf).Select(x => (AccountId?)x.Id).SingleOrDefaultAsync(cancellationToken);

    public void Add(Account account) => db.Accounts.Add(account);
}

internal sealed class OtpChallengeRepository(IdentityDbContext db) : IOtpChallengeRepository
{
    public Task<OtpChallenge?> GetLatestOpenAsync(string phone, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.OtpChallenges
            .Where(x => x.Phone == phone && x.ConsumedAt == null && x.ExpiresAt > now)
            .OrderByDescending(x => x.IssuedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<DateTimeOffset?> LockedUntilAsync(string phone, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.OtpChallenges.Where(x => x.Phone == phone && x.LockedUntil > now).MaxAsync(x => x.LockedUntil, cancellationToken);

    public async Task<IReadOnlyList<DateTimeOffset>> IssuedForPhoneSinceAsync(string phone, DateTimeOffset since, CancellationToken cancellationToken) =>
        await db.OtpChallenges.Where(x => x.Phone == phone && x.IssuedAt > since).Select(x => x.IssuedAt).ToListAsync(cancellationToken);

    public Task<int> CountForIpSinceAsync(string ipAddress, DateTimeOffset since, CancellationToken cancellationToken) =>
        db.OtpChallenges.CountAsync(x => x.IpAddress == ipAddress && x.IssuedAt > since, cancellationToken);

    public void Add(OtpChallenge challenge) => db.OtpChallenges.Add(challenge);
}

internal sealed class SessionRepository(IdentityDbContext db) : ISessionRepository
{
    public Task<Session?> GetAsync(SessionId id, CancellationToken cancellationToken) =>
        db.Sessions.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Session>> ListActiveAsync(AccountId accountId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Sessions.Where(x => x.AccountId == accountId && x.RevokedAt == null && x.ExpiresAt > now).ToListAsync(cancellationToken);

    public void Add(Session session) => db.Sessions.Add(session);
}

/// <summary>Fábrica usada pelo "dotnet ef migrations add" (só gera o modelo).</summary>
internal sealed class IdentityDbContextDesignFactory : IDesignTimeDbContextFactory<IdentityDbContext>
{
    public IdentityDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", IdentityModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new IdentityDbContext(options, services);
    }
}
