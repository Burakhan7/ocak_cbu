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

    [Fact]
    public async Task District_catalog_becomes_closed_child_accounts_without_passwords_or_contact_fields()
    {
        await using var db = CreateDb();
        foreach (var (name, slug) in ManisaDistrictCatalog.All)
        {
            db.Districts.Add(new District { Name = name, Slug = slug, IsActive = false });
        }

        await db.SaveChangesAsync();
        var bootstrap = CreateBootstrap(db);
        await bootstrap.EnsureAsync();
        await bootstrap.EnsureAsync();

        var districts = await db.Districts.ToListAsync();
        districts.Should().OnlyContain(district =>
            district.PresidentName == null && district.Address == null && district.Phone == null);

        var yunusemre = districts.Single(district => district.Slug == TeskilatAccounts.ParentDistrictSlug);
        var accounts = await db.TeskilatAccounts.ToListAsync();
        accounts.Should().HaveCount(ManisaDistrictCatalog.All.Length - 1);
        accounts.Should().OnlyContain(account =>
            account.Rank == TeskilatRank.Child
            && account.IsActive == false
            && account.PasswordHash == string.Empty
            && account.DistrictId != yunusemre.Id);
        accounts.Select(account => account.Name).Should().BeEquivalentTo(
            ManisaDistrictCatalog.All.Where(district => district.Slug != TeskilatAccounts.ParentDistrictSlug).Select(district => district.Name));
        accounts.Should().NotContain(account => account.Name == yunusemre.Name);
        TeskilatAccounts.ParentName.Should().Be("Yunusemre");
        yunusemre.Name.Should().Be(TeskilatAccounts.ParentName);
        accounts.Select(account => account.Name).Should().Contain(["Akhisar", "Şehzadeler"]);
    }

    [Fact]
    public async Task Env_password_signs_the_parent_in()
    {
        const string password = "parent-signin-test";
        await using var db = CreateDb();
        var bootstrap = CreateBootstrap(db);
        var signIn = new TeskilatSignInService(db, new PasswordHasher<TeskilatAccount>());

        using (new EnvVar(TeskilatAccounts.ParentPasswordEnvironmentVariable, password))
        {
            await bootstrap.EnsureAsync();
        }

        var account = await signIn.FindByPasswordAsync(TeskilatAccounts.ParentName, password);
        account.Should().NotBeNull();
        account!.Rank.Should().Be(TeskilatRank.Parent);
        account.Name.Should().Be(TeskilatAccounts.ParentName);
        account.PasswordHash.Should().NotBe(password);
        (await signIn.FindByPasswordAsync(TeskilatAccounts.ParentName, "baska-sifre")).Should().BeNull();
        (await signIn.FindByPasswordAsync("Manisa Yunusemre Merkez Teşkilatı", password)).Should().BeNull();
    }

    [Fact]
    public async Task Changing_the_env_password_changes_the_accepted_password()
    {
        const string first = "parent-first-test";
        const string second = "parent-second-test";
        await using var db = CreateDb();
        var bootstrap = CreateBootstrap(db);
        var signIn = new TeskilatSignInService(db, new PasswordHasher<TeskilatAccount>());

        using (new EnvVar(TeskilatAccounts.ParentPasswordEnvironmentVariable, first))
        {
            await bootstrap.EnsureAsync();
        }

        (await signIn.FindByPasswordAsync(TeskilatAccounts.ParentName, first)).Should().NotBeNull();

        using (new EnvVar(TeskilatAccounts.ParentPasswordEnvironmentVariable, second))
        {
            await bootstrap.EnsureAsync();
        }

        (await db.TeskilatAccounts.CountAsync(account => account.Rank == TeskilatRank.Parent)).Should().Be(1);
        (await signIn.FindByPasswordAsync(TeskilatAccounts.ParentName, first)).Should().BeNull();
        var signedIn = await signIn.FindByPasswordAsync(TeskilatAccounts.ParentName, second);
        signedIn.Should().NotBeNull();
        signedIn!.PasswordHash.Should().NotBe(second);
        signedIn.PasswordHash.Should().NotContain(second);
    }

    [Fact]
    public async Task Missing_env_does_not_wipe_an_existing_parent()
    {
        const string password = "parent-kept-test";
        await using var db = CreateDb();
        var hasher = new PasswordHasher<TeskilatAccount>();
        var account = new TeskilatAccount
        {
            Name = TeskilatAccounts.ParentName,
            NormalizedName = TeskilatAccounts.NormalizeName(TeskilatAccounts.ParentName),
            Rank = TeskilatRank.Parent,
            IsActive = true,
        };
        account.PasswordHash = hasher.HashPassword(account, password);
        db.TeskilatAccounts.Add(account);
        await db.SaveChangesAsync();
        var hash = account.PasswordHash;

        var bootstrap = CreateBootstrap(db);
        using (new EnvVar(TeskilatAccounts.ParentPasswordEnvironmentVariable, null))
        {
            await bootstrap.EnsureAsync();
        }

        using (new EnvVar(TeskilatAccounts.ParentPasswordEnvironmentVariable, "   "))
        {
            await bootstrap.EnsureAsync();
        }

        var stored = await db.TeskilatAccounts.SingleAsync();
        stored.Id.Should().Be(account.Id);
        stored.IsActive.Should().BeTrue();
        stored.PasswordHash.Should().Be(hash);
        (await new TeskilatSignInService(db, hasher).FindByPasswordAsync(TeskilatAccounts.ParentName, password))
            .Should().NotBeNull();
    }

    [Fact]
    public async Task Former_parent_name_becomes_the_district_name_without_wiping_the_password()
    {
        const string password = "parent-kept-test";
        const string formerName = "Manisa Yunusemre Merkez Teşkilatı";
        await using var db = CreateDb();
        var hasher = new PasswordHasher<TeskilatAccount>();
        var account = new TeskilatAccount
        {
            Name = formerName,
            NormalizedName = TeskilatAccounts.NormalizeName(formerName),
            Rank = TeskilatRank.Parent,
            IsActive = true,
        };
        account.PasswordHash = hasher.HashPassword(account, password);
        db.TeskilatAccounts.Add(account);
        await db.SaveChangesAsync();
        var hash = account.PasswordHash;

        using (new EnvVar(TeskilatAccounts.ParentPasswordEnvironmentVariable, null))
        {
            await CreateBootstrap(db).EnsureAsync();
        }

        var stored = await db.TeskilatAccounts.SingleAsync();
        stored.Name.Should().Be("Yunusemre");
        stored.NormalizedName.Should().Be(TeskilatAccounts.NormalizeName("Yunusemre"));
        stored.PasswordHash.Should().Be(hash);
        var signIn = new TeskilatSignInService(db, hasher);
        (await signIn.FindByPasswordAsync("Yunusemre", password)).Should().NotBeNull();
        (await signIn.FindByPasswordAsync(formerName, password)).Should().BeNull();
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
