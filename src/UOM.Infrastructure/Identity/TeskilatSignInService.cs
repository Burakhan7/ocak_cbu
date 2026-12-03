using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using UOM.Domain.Constants;
using UOM.Domain.Entities;
using UOM.Infrastructure.Persistence;

namespace UOM.Infrastructure.Identity;

public sealed class TeskilatSignInService(AppDbContext db, IPasswordHasher<TeskilatAccount> passwordHasher)
{
    public async Task<TeskilatAccount?> FindByPasswordAsync(
        string name,
        string password,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrEmpty(password))
        {
            return null;
        }

        var normalized = TeskilatAccounts.NormalizeName(name);
        var account = await db.TeskilatAccounts
            .FirstOrDefaultAsync(a => a.NormalizedName == normalized && a.IsActive, cancellationToken);

        if (account is null || string.IsNullOrEmpty(account.PasswordHash))
        {
            return null;
        }

        var result = passwordHasher.VerifyHashedPassword(account, account.PasswordHash, password);
        if (result == PasswordVerificationResult.Failed)
        {
            return null;
        }

        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            account.PasswordHash = passwordHasher.HashPassword(account, password);
            await db.SaveChangesAsync(cancellationToken);
        }

        return account;
    }
}
