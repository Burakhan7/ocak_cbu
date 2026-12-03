using Microsoft.EntityFrameworkCore;
using UOM.Domain.Enums;
using UOM.Infrastructure.Persistence;

namespace UOM.Infrastructure.Identity;

public sealed class TeskilatSendPolicy(AppDbContext db)
{
    public async Task<bool> CanSendAsync(int fromAccountId, int toAccountId, CancellationToken cancellationToken = default)
    {
        if (fromAccountId == toAccountId)
        {
            return false;
        }

        var from = await db.TeskilatAccounts.AsNoTracking()
            .FirstOrDefaultAsync(account => account.Id == fromAccountId, cancellationToken);
        var to = await db.TeskilatAccounts.AsNoTracking()
            .FirstOrDefaultAsync(account => account.Id == toAccountId, cancellationToken);
        if (from is null || to is null)
        {
            return false;
        }

        if (from.Rank == TeskilatRank.Parent)
        {
            return true;
        }

        if (to.Rank == TeskilatRank.Parent)
        {
            return true;
        }

        var childToChildEnabled = await db.TeskilatCommunicationSettings.AsNoTracking()
            .Select(setting => (bool?)setting.ChildToChildEnabled)
            .FirstOrDefaultAsync(cancellationToken);
        if (childToChildEnabled == false)
        {
            return false;
        }

        var pairOpen = await db.TeskilatSendPermissions.AsNoTracking()
            .Where(permission => permission.FromAccountId == fromAccountId && permission.ToAccountId == toAccountId)
            .Select(permission => (bool?)permission.IsOpen)
            .FirstOrDefaultAsync(cancellationToken);
        return pairOpen is null or true;
    }
}
