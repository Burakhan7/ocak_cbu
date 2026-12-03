using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using UOM.Domain.Constants;
using UOM.Domain.Entities;
using UOM.Domain.Enums;

namespace UOM.Infrastructure.Persistence.Seed;

public sealed class TeskilatParentBootstrap(
    AppDbContext db,
    IPasswordHasher<TeskilatAccount> passwordHasher,
    ILogger<TeskilatParentBootstrap> logger)
{
    private const string PreviousParentName = "Manisa Yunusemre Merkez Teşkilatı";
    public async Task EnsureAsync(CancellationToken cancellationToken = default)
    {
        await EnsureChildAccountsAsync(cancellationToken);
        await EnsureParentAsync(cancellationToken);
        await EnsurePermissionsAsync(cancellationToken);
    }

    private async Task EnsureParentAsync(CancellationToken cancellationToken)
    {
        var password = Environment.GetEnvironmentVariable(TeskilatAccounts.ParentPasswordEnvironmentVariable);
        var account = await FindParentAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(password))
        {
            if (account is not null && UseDistrictName(account))
            {
                await db.SaveChangesAsync(cancellationToken);
                logger.LogInformation("Teşkilat parent adı ilçe adına çekildi: {Name}.", account.Name);
                return;
            }

            logger.LogInformation(
                "{Variable} is not set; teşkilat parent account was left unchanged.",
                TeskilatAccounts.ParentPasswordEnvironmentVariable);
            return;
        }

        if (account is null)
        {
            account = new TeskilatAccount
            {
                Name = TeskilatAccounts.ParentName,
                NormalizedName = TeskilatAccounts.NormalizeName(TeskilatAccounts.ParentName),
                Rank = TeskilatRank.Parent,
                IsActive = true,
            };
            account.PasswordHash = passwordHasher.HashPassword(account, password);
            db.TeskilatAccounts.Add(account);
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Bootstrapped teşkilat parent account {Name}.", account.Name);
            return;
        }

        var renamed = UseDistrictName(account);
        if (PasswordMatches(account, password))
        {
            if (renamed)
            {
                await db.SaveChangesAsync(cancellationToken);
                logger.LogInformation("Teşkilat parent adı ilçe adına çekildi: {Name}.", account.Name);
            }

            return;
        }

        account.PasswordHash = passwordHasher.HashPassword(account, password);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Updated teşkilat parent password for {Name}.", account.Name);
    }

    private async Task<TeskilatAccount?> FindParentAsync(CancellationToken cancellationToken)
    {
        var normalized = TeskilatAccounts.NormalizeName(TeskilatAccounts.ParentName);
        var previous = TeskilatAccounts.NormalizeName(PreviousParentName);
        return await db.TeskilatAccounts.FirstOrDefaultAsync(
            candidate => candidate.Rank == TeskilatRank.Parent
                || candidate.NormalizedName == normalized
                || candidate.NormalizedName == previous,
            cancellationToken);
    }

    private static bool UseDistrictName(TeskilatAccount account)
    {
        var normalized = TeskilatAccounts.NormalizeName(TeskilatAccounts.ParentName);
        if (account.Name == TeskilatAccounts.ParentName && account.NormalizedName == normalized)
        {
            return false;
        }

        account.Name = TeskilatAccounts.ParentName;
        account.NormalizedName = normalized;
        return true;
    }

    private bool PasswordMatches(TeskilatAccount account, string password)
    {
        if (string.IsNullOrEmpty(account.PasswordHash))
        {
            return false;
        }

        return passwordHasher.VerifyHashedPassword(account, account.PasswordHash, password)
            == PasswordVerificationResult.Success;
    }

    private async Task EnsureChildAccountsAsync(CancellationToken cancellationToken)
    {
        var districts = await db.Districts
            .Where(district => district.Slug != TeskilatAccounts.ParentDistrictSlug)
            .ToListAsync(cancellationToken);
        if (districts.Count == 0)
        {
            return;
        }

        var linked = await db.TeskilatAccounts
            .Where(account => account.DistrictId != null)
            .Select(account => account.DistrictId!.Value)
            .ToListAsync(cancellationToken);
        var linkedIds = linked.ToHashSet();
        var added = false;

        foreach (var district in districts)
        {
            if (linkedIds.Contains(district.Id))
            {
                continue;
            }

            var name = district.Name.Trim();
            db.TeskilatAccounts.Add(new TeskilatAccount
            {
                Name = name,
                NormalizedName = TeskilatAccounts.NormalizeName(name),
                Rank = TeskilatRank.Child,
                DistrictId = district.Id,
                IsActive = false,
                PasswordHash = string.Empty,
            });
            added = true;
        }

        if (!added)
        {
            return;
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Bootstrapped {Count} closed teşkilat child accounts.", districts.Count(district => !linkedIds.Contains(district.Id)));
    }

    private async Task EnsurePermissionsAsync(CancellationToken cancellationToken)
    {
        if (!await db.TeskilatCommunicationSettings.AnyAsync(cancellationToken))
        {
            db.TeskilatCommunicationSettings.Add(new TeskilatCommunicationSetting
            {
                ChildToChildEnabled = true,
            });
            await db.SaveChangesAsync(cancellationToken);
        }

        var childIds = await db.TeskilatAccounts
            .Where(account => account.Rank == TeskilatRank.Child)
            .Select(account => account.Id)
            .ToListAsync(cancellationToken);
        if (childIds.Count < 2)
        {
            return;
        }

        var existing = await db.TeskilatSendPermissions
            .Select(permission => new { permission.FromAccountId, permission.ToAccountId })
            .ToListAsync(cancellationToken);
        var known = existing.Select(permission => (permission.FromAccountId, permission.ToAccountId)).ToHashSet();
        var added = 0;
        foreach (var fromId in childIds)
        {
            foreach (var toId in childIds)
            {
                if (fromId == toId || !known.Add((fromId, toId)))
                {
                    continue;
                }

                db.TeskilatSendPermissions.Add(new TeskilatSendPermission
                {
                    FromAccountId = fromId,
                    ToAccountId = toId,
                    IsOpen = true,
                });
                added++;
            }
        }

        if (added == 0)
        {
            return;
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Bootstrapped {Count} open teşkilat send permissions.", added);
    }
}
