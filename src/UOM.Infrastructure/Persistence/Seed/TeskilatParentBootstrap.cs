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
    public async Task EnsureAsync(CancellationToken cancellationToken = default)
    {
        await EnsureChildAccountsAsync(cancellationToken);
        await EnsureParentAsync(cancellationToken);
    }

    private async Task EnsureParentAsync(CancellationToken cancellationToken)
    {
        var password = Environment.GetEnvironmentVariable(TeskilatAccounts.ParentPasswordEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(password))
        {
            logger.LogInformation(
                "{Variable} is not set; teşkilat parent account was left unchanged.",
                TeskilatAccounts.ParentPasswordEnvironmentVariable);
            return;
        }

        var normalized = TeskilatAccounts.NormalizeName(TeskilatAccounts.ParentName);
        var account = await db.TeskilatAccounts.FirstOrDefaultAsync(
            candidate => candidate.Rank == TeskilatRank.Parent || candidate.NormalizedName == normalized,
            cancellationToken);
        if (account is null)
        {
            account = new TeskilatAccount
            {
                Name = TeskilatAccounts.ParentName,
                NormalizedName = normalized,
                Rank = TeskilatRank.Parent,
                IsActive = true,
            };
            account.PasswordHash = passwordHasher.HashPassword(account, password);
            db.TeskilatAccounts.Add(account);
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Bootstrapped teşkilat parent account {Name}.", account.Name);
            return;
        }

        if (PasswordMatches(account, password))
        {
            return;
        }

        account.PasswordHash = passwordHasher.HashPassword(account, password);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Updated teşkilat parent password for {Name}.", account.Name);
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
}
