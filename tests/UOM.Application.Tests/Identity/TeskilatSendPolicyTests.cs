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

namespace UOM.Application.Tests.Identity;

public class TeskilatSendPolicyTests
{
    [Fact]
    public async Task Default_allows_every_directed_child_pair()
    {
        await using var db = CreateDb();
        var (children, _) = await SeedAsync(db, childCount: 3, withParent: false);
        var policy = new TeskilatSendPolicy(db);

        foreach (var from in children)
        {
            (await policy.CanSendAsync(from.Id, from.Id)).Should().BeFalse();
            foreach (var to in children.Where(account => account.Id != from.Id))
            {
                (await policy.CanSendAsync(from.Id, to.Id)).Should().BeTrue();
            }
        }
    }

    [Fact]
    public async Task Closing_one_pair_blocks_only_that_pair_and_parent_reach_stays_allowed()
    {
        await using var db = CreateDb();
        var (children, parent) = await SeedAsync(db, childCount: 3, withParent: true);
        var policy = new TeskilatSendPolicy(db);
        var permissions = new TeskilatPermissionService(db);
        var closed = await db.TeskilatSendPermissions.SingleAsync(pair =>
            pair.FromAccountId == children[0].Id && pair.ToAccountId == children[1].Id);
        (await permissions.SetPairAsync(closed.Id, isOpen: false)).Should().BeTrue();

        db.TeskilatSendPermissions.Add(new TeskilatSendPermission
        {
            FromAccountId = parent!.Id,
            ToAccountId = children[1].Id,
            IsOpen = false,
        });
        await db.SaveChangesAsync();

        (await policy.CanSendAsync(children[0].Id, children[1].Id)).Should().BeFalse();
        (await policy.CanSendAsync(children[1].Id, children[0].Id)).Should().BeTrue();
        (await policy.CanSendAsync(children[0].Id, children[2].Id)).Should().BeTrue();
        (await policy.CanSendAsync(children[2].Id, children[0].Id)).Should().BeTrue();
        (await policy.CanSendAsync(children[1].Id, children[2].Id)).Should().BeTrue();
        (await policy.CanSendAsync(parent.Id, children[1].Id)).Should().BeTrue();
        (await policy.CanSendAsync(parent.Id, children[0].Id)).Should().BeTrue();
        (await policy.CanSendAsync(children[0].Id, parent.Id)).Should().BeTrue();
    }

    [Fact]
    public async Task Global_switch_blocks_child_sends_and_parent_reach_stays_allowed()
    {
        await using var db = CreateDb();
        var (children, parent) = await SeedAsync(db, childCount: 3, withParent: true);
        var policy = new TeskilatSendPolicy(db);
        var permissions = new TeskilatPermissionService(db);
        await permissions.SetChildToChildAsync(false);

        foreach (var from in children)
        {
            foreach (var to in children.Where(account => account.Id != from.Id))
            {
                (await policy.CanSendAsync(from.Id, to.Id)).Should().BeFalse();
            }

            (await policy.CanSendAsync(from.Id, parent!.Id)).Should().BeTrue();
            (await policy.CanSendAsync(parent.Id, from.Id)).Should().BeTrue();
        }

        var closed = await db.TeskilatSendPermissions.SingleAsync(pair =>
            pair.FromAccountId == children[0].Id && pair.ToAccountId == children[1].Id);
        (await permissions.SetPairAsync(closed.Id, isOpen: false)).Should().BeTrue();
        await permissions.SetChildToChildAsync(true);

        (await policy.CanSendAsync(children[0].Id, children[1].Id)).Should().BeFalse();
        (await policy.CanSendAsync(children[1].Id, children[0].Id)).Should().BeTrue();
        (await policy.CanSendAsync(children[0].Id, children[2].Id)).Should().BeTrue();
        (await policy.CanSendAsync(parent!.Id, children[1].Id)).Should().BeTrue();
    }

    [Fact]
    public async Task District_accounts_start_with_every_open_pair_and_no_new_secrets()
    {
        await using var db = CreateDb();
        foreach (var (name, slug) in ManisaDistrictCatalog.All)
        {
            db.Districts.Add(new District { Name = name, Slug = slug, IsActive = false });
        }

        var parent = new TeskilatAccount
        {
            Name = TeskilatAccounts.ParentName,
            NormalizedName = TeskilatAccounts.NormalizeName(TeskilatAccounts.ParentName),
            Rank = TeskilatRank.Parent,
            IsActive = true,
            PasswordHash = "already-hashed",
        };
        db.TeskilatAccounts.Add(parent);
        await db.SaveChangesAsync();

        var bootstrap = new TeskilatParentBootstrap(
            db,
            new PasswordHasher<TeskilatAccount>(),
            NullLogger<TeskilatParentBootstrap>.Instance);
        using (new EnvVar(TeskilatAccounts.ParentPasswordEnvironmentVariable, null))
        {
            await bootstrap.EnsureAsync();
            await bootstrap.EnsureAsync();
        }

        var children = await db.TeskilatAccounts.Where(account => account.Rank == TeskilatRank.Child).ToListAsync();
        children.Should().HaveCount(ManisaDistrictCatalog.All.Length - 1);
        children.Should().OnlyContain(account => account.PasswordHash == string.Empty);
        (await db.Districts.ToListAsync()).Should().OnlyContain(district =>
            district.PresidentName == null && district.Address == null && district.Phone == null);
        (await db.TeskilatAccounts.SingleAsync(account => account.Id == parent.Id)).PasswordHash.Should().Be("already-hashed");

        var pairs = await db.TeskilatSendPermissions.ToListAsync();
        var childIds = children.Select(account => account.Id).ToHashSet();
        pairs.Should().HaveCount(childIds.Count * (childIds.Count - 1));
        pairs.Should().OnlyContain(pair => pair.IsOpen && childIds.Contains(pair.FromAccountId) && childIds.Contains(pair.ToAccountId));
        pairs.Should().NotContain(pair => pair.FromAccountId == parent.Id || pair.ToAccountId == parent.Id);
        (await db.TeskilatCommunicationSettings.SingleAsync()).ChildToChildEnabled.Should().BeTrue();

        pairs[0].IsOpen = false;
        (await db.TeskilatCommunicationSettings.SingleAsync()).ChildToChildEnabled = false;
        await db.SaveChangesAsync();
        using (new EnvVar(TeskilatAccounts.ParentPasswordEnvironmentVariable, null))
        {
            await bootstrap.EnsureAsync();
        }

        (await db.TeskilatSendPermissions.SingleAsync(pair => pair.Id == pairs[0].Id)).IsOpen.Should().BeFalse();
        (await db.TeskilatCommunicationSettings.SingleAsync()).ChildToChildEnabled.Should().BeFalse();
        (await db.TeskilatSendPermissions.CountAsync()).Should().Be(pairs.Count);
    }

    private static async Task<(List<TeskilatAccount> Children, TeskilatAccount? Parent)> SeedAsync(
        AppDbContext db,
        int childCount,
        bool withParent)
    {
        var children = new List<TeskilatAccount>();
        for (var index = 0; index < childCount; index++)
        {
            children.Add(new TeskilatAccount
            {
                Name = $"İlçe {index + 1}",
                NormalizedName = TeskilatAccounts.NormalizeName($"İlçe {index + 1}"),
                Rank = TeskilatRank.Child,
                IsActive = false,
                PasswordHash = string.Empty,
            });
        }

        db.TeskilatAccounts.AddRange(children);
        TeskilatAccount? parent = null;
        if (withParent)
        {
            parent = new TeskilatAccount
            {
                Name = TeskilatAccounts.ParentName,
                NormalizedName = TeskilatAccounts.NormalizeName(TeskilatAccounts.ParentName),
                Rank = TeskilatRank.Parent,
                IsActive = true,
                PasswordHash = "hashed",
            };
            db.TeskilatAccounts.Add(parent);
        }

        await db.SaveChangesAsync();
        var bootstrap = new TeskilatParentBootstrap(
            db,
            new PasswordHasher<TeskilatAccount>(),
            NullLogger<TeskilatParentBootstrap>.Instance);
        using (new EnvVar(TeskilatAccounts.ParentPasswordEnvironmentVariable, null))
        {
            await bootstrap.EnsureAsync();
        }

        return (children, parent);
    }

    private static AppDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options, new SystemClock(), new NullAuditUserProvider());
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
