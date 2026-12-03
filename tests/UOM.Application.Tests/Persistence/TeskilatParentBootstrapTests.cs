using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UOM.Application.Abstractions;
using UOM.Domain.Constants;
using UOM.Domain.Entities;
using UOM.Domain.Enums;
using UOM.Infrastructure.Identity;
using UOM.Infrastructure.Persistence;
using UOM.Infrastructure.Persistence.Seed;
using UOM.Infrastructure.Time;

namespace UOM.Application.Tests.Persistence;

public class TeskilatParentBootstrapTests
{
    [Fact]
    public async Task Missing_or_blank_password_skips_bootstrap()
    {
        await using var db = CreateDb();
        var bootstrap = CreateBootstrap(db);

        using (new EnvVar(TeskilatAccounts.ParentPasswordEnvironmentVariable, null))
        {
            await bootstrap.EnsureAsync();
        }

        using (new EnvVar(TeskilatAccounts.ParentPasswordEnvironmentVariable, "   "))
        {
            await bootstrap.EnsureAsync();
        }

        (await db.TeskilatAccounts.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Password_creates_one_parent_and_does_not_repeat_or_seed_districts()
    {
        const string password = "parent-bootstrap-test";
        var createdAt = new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        await using var db = CreateDb(new FixedClock(createdAt));
        var bootstrap = CreateBootstrap(db);

        using (new EnvVar(TeskilatAccounts.ParentPasswordEnvironmentVariable, password))
        {
            await bootstrap.EnsureAsync();
            await bootstrap.EnsureAsync();
        }

        var accounts = await db.TeskilatAccounts.ToListAsync();
        var account = accounts.Should().ContainSingle().Subject;
        account.Name.Should().Be(TeskilatAccounts.ParentName);
        account.NormalizedName.Should().Be(TeskilatAccounts.NormalizeName(TeskilatAccounts.ParentName));
        account.Rank.Should().Be(TeskilatRank.Parent);
        account.IsActive.Should().BeTrue();
        account.PasswordHash.Should().NotBe(password);
        account.PasswordHash.Should().NotContain(password);
        account.CreatedAtUtc.Should().Be(createdAt);

        new PasswordHasher<TeskilatAccount>()
            .VerifyHashedPassword(account, account.PasswordHash, password)
            .Should().Be(PasswordVerificationResult.Success);
    }

    private static TeskilatParentBootstrap CreateBootstrap(AppDbContext db) =>
        new(db, new PasswordHasher<TeskilatAccount>(), NullLogger<TeskilatParentBootstrap>.Instance);

    private static AppDbContext CreateDb(IClock? clock = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new AppDbContext(options, clock ?? new SystemClock(), new NullAuditUserProvider());
    }

    private sealed class FixedClock(DateTime utcNow) : IClock
    {
        public DateTime UtcNow { get; } = utcNow;
    }

    private sealed class EnvVar : IDisposable
    {
        private readonly string _name;
        private readonly string? _previous;

        public EnvVar(string name, string? value)
        {
            _name = name;
            _previous = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, value);
        }

        public void Dispose() => Environment.SetEnvironmentVariable(_name, _previous);
    }
}
