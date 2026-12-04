using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using UOM.Domain.Entities;
using UOM.Domain.Enums;
using UOM.Infrastructure.Persistence;

namespace UOM.Infrastructure.Identity;

public sealed record TeskilatAccountRow(int Id, string Name, TeskilatRank Rank, bool IsOpen);

public sealed record TeskilatAccountCommandResult(bool Succeeded, string? Error);

public sealed class TeskilatAccountService(AppDbContext db, IPasswordHasher<TeskilatAccount> passwordHasher)
{
    public const int MinimumPasswordLength = 8;

    public async Task<TeskilatAccount?> FindActiveAsync(int id, CancellationToken cancellationToken = default) =>
        await db.TeskilatAccounts.FirstOrDefaultAsync(account => account.Id == id && account.IsActive, cancellationToken);

    public async Task<IReadOnlyList<TeskilatAccountRow>> ListAsync(CancellationToken cancellationToken = default)
    {
        var accounts = await db.TeskilatAccounts.AsNoTracking().ToListAsync(cancellationToken);
        var compare = StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), ignoreCase: true);
        return accounts
            .OrderBy(account => account.Rank == TeskilatRank.Parent ? 0 : 1)
            .ThenBy(account => account.Name, compare)
            .Select(account => new TeskilatAccountRow(account.Id, account.Name, account.Rank, account.IsActive))
            .ToList();
    }

    public async Task<TeskilatAccountCommandResult> OpenChildAsync(
        int id,
        string password,
        CancellationToken cancellationToken = default)
    {
        if (InvalidPassword(password) is { } invalid)
        {
            return invalid;
        }

        var account = await db.TeskilatAccounts
            .FirstOrDefaultAsync(candidate => candidate.Id == id && candidate.Rank == TeskilatRank.Child, cancellationToken);
        if (account is null)
        {
            return new TeskilatAccountCommandResult(false, "Hesap bulunamadı.");
        }

        if (account.IsActive)
        {
            return new TeskilatAccountCommandResult(false, "Bu hesap zaten açık.");
        }

        account.PasswordHash = passwordHasher.HashPassword(account, password);
        account.IsActive = true;
        await db.SaveChangesAsync(cancellationToken);
        return new TeskilatAccountCommandResult(true, null);
    }

    public async Task<TeskilatAccountCommandResult> SetChildPasswordAsync(
        int id,
        string password,
        CancellationToken cancellationToken = default)
    {
        if (InvalidPassword(password) is { } invalid)
        {
            return invalid;
        }

        var account = await db.TeskilatAccounts
            .FirstOrDefaultAsync(candidate => candidate.Id == id && candidate.Rank == TeskilatRank.Child, cancellationToken);
        if (account is null)
        {
            return new TeskilatAccountCommandResult(false, "Hesap bulunamadı.");
        }

        account.PasswordHash = passwordHasher.HashPassword(account, password);
        account.IsActive = true;
        await db.SaveChangesAsync(cancellationToken);
        return new TeskilatAccountCommandResult(true, null);
    }

    public async Task<bool> CloseChildAsync(int id, CancellationToken cancellationToken = default)
    {
        var account = await db.TeskilatAccounts
            .FirstOrDefaultAsync(candidate => candidate.Id == id && candidate.Rank == TeskilatRank.Child, cancellationToken);
        if (account is null)
        {
            return false;
        }

        account.IsActive = false;
        account.PasswordHash = string.Empty;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static TeskilatAccountCommandResult? InvalidPassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < MinimumPasswordLength)
        {
            return new TeskilatAccountCommandResult(false, "Şifre en az 8 karakter olmalıdır.");
        }

        if (password.Length > 200)
        {
            return new TeskilatAccountCommandResult(false, "Şifre en fazla 200 karakter olabilir.");
        }

        return null;
    }
}
