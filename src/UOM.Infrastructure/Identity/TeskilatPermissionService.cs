using System.Globalization;
using Microsoft.EntityFrameworkCore;
using UOM.Domain.Entities;
using UOM.Domain.Enums;
using UOM.Infrastructure.Persistence;

namespace UOM.Infrastructure.Identity;

public sealed record TeskilatPermissionRow(int Id, string FromName, string ToName, bool IsOpen);

public sealed class TeskilatPermissionService(AppDbContext db)
{
    public async Task<bool> ChildToChildEnabledAsync(CancellationToken cancellationToken = default)
    {
        var enabled = await db.TeskilatCommunicationSettings.AsNoTracking()
            .Select(setting => (bool?)setting.ChildToChildEnabled)
            .FirstOrDefaultAsync(cancellationToken);
        return enabled ?? true;
    }

    public async Task<IReadOnlyList<TeskilatPermissionRow>> ListAsync(CancellationToken cancellationToken = default)
    {
        var names = await db.TeskilatAccounts.AsNoTracking()
            .ToDictionaryAsync(account => account.Id, account => account.Name, cancellationToken);
        var pairs = await db.TeskilatSendPermissions.AsNoTracking().ToListAsync(cancellationToken);
        var compare = StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), ignoreCase: true);
        return pairs
            .Where(pair => names.ContainsKey(pair.FromAccountId) && names.ContainsKey(pair.ToAccountId))
            .OrderBy(pair => names[pair.FromAccountId], compare)
            .ThenBy(pair => names[pair.ToAccountId], compare)
            .Select(pair => new TeskilatPermissionRow(pair.Id, names[pair.FromAccountId], names[pair.ToAccountId], pair.IsOpen))
            .ToList();
    }

    public async Task SetChildToChildAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        var setting = await db.TeskilatCommunicationSettings.FirstOrDefaultAsync(cancellationToken);
        if (setting is null)
        {
            db.TeskilatCommunicationSettings.Add(new TeskilatCommunicationSetting
            {
                ChildToChildEnabled = enabled,
            });
        }
        else
        {
            setting.ChildToChildEnabled = enabled;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> SetPairAsync(int id, bool isOpen, CancellationToken cancellationToken = default)
    {
        var pair = await db.TeskilatSendPermissions.FirstOrDefaultAsync(permission => permission.Id == id, cancellationToken);
        if (pair is null)
        {
            return false;
        }

        var fromRank = await db.TeskilatAccounts
            .Where(account => account.Id == pair.FromAccountId)
            .Select(account => (TeskilatRank?)account.Rank)
            .FirstOrDefaultAsync(cancellationToken);
        var toRank = await db.TeskilatAccounts
            .Where(account => account.Id == pair.ToAccountId)
            .Select(account => (TeskilatRank?)account.Rank)
            .FirstOrDefaultAsync(cancellationToken);
        if (fromRank != TeskilatRank.Child || toRank != TeskilatRank.Child)
        {
            return false;
        }

        pair.IsOpen = isOpen;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
