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
        var password = Environment.GetEnvironmentVariable(TeskilatAccounts.ParentPasswordEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(password))
        {
            logger.LogInformation(
                "{Variable} is not set; teşkilat parent account was not created.",
                TeskilatAccounts.ParentPasswordEnvironmentVariable);
            return;
        }

        var normalized = TeskilatAccounts.NormalizeName(TeskilatAccounts.ParentName);
        var exists = await db.TeskilatAccounts.AnyAsync(
            account => account.Rank == TeskilatRank.Parent || account.NormalizedName == normalized,
            cancellationToken);
        if (exists)
        {
            return;
        }

        var account = new TeskilatAccount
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
    }
}
