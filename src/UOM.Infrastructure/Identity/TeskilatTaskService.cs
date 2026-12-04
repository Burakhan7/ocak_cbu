using System.Globalization;
using Microsoft.EntityFrameworkCore;
using UOM.Domain.Entities;
using UOM.Domain.Enums;
using UOM.Infrastructure.Persistence;
using UOM.Infrastructure.Persistence.Seed;

namespace UOM.Infrastructure.Identity;

public sealed record TeskilatTaskListItem(int Id, string Title, string Body, string AssigneeName);

public sealed record TeskilatTaskView(int Id, string Title, string Body, string AssigneeName);

public sealed record TeskilatTaskChildOption(int Id, string Name);

public sealed record TeskilatBoardDistrict(string Name, string Slug);

public sealed record TeskilatBoardDistricts(
    IReadOnlyList<TeskilatBoardDistrict> Connected,
    IReadOnlyList<TeskilatBoardDistrict> Districts);

public sealed record TeskilatTaskCommandResult(bool Succeeded, bool Forbidden, int? TaskId, string? Error)
{
    public static TeskilatTaskCommandResult Ok(int taskId) => new(true, false, taskId, null);

    public static TeskilatTaskCommandResult Fail(string error) => new(false, false, null, error);

    public static TeskilatTaskCommandResult NotAllowed() => new(false, true, null, null);
}

public sealed class TeskilatTaskService(AppDbContext db)
{
    public const int MaxTitleLength = 200;

    public const int MaxBodyLength = 2000;

    public async Task<IReadOnlyList<TeskilatTaskChildOption>> ChildrenAsync(CancellationToken cancellationToken = default)
    {
        var children = await db.TeskilatAccounts.AsNoTracking()
            .Where(account => account.Rank == TeskilatRank.Child)
            .Select(account => new TeskilatTaskChildOption(account.Id, account.Name))
            .ToListAsync(cancellationToken);
        var compare = StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), ignoreCase: true);
        return children.OrderBy(child => child.Name, compare).ToList();
    }

    public async Task<IReadOnlyList<TeskilatTaskListItem>> ListAsync(
        TeskilatAccount viewer,
        CancellationToken cancellationToken = default)
    {
        var tasks = await Visible(viewer)
            .OrderByDescending(task => task.CreatedAtUtc)
            .ThenByDescending(task => task.Id)
            .ToListAsync(cancellationToken);
        if (tasks.Count == 0)
        {
            return [];
        }

        var names = await db.TeskilatAccounts.AsNoTracking()
            .ToDictionaryAsync(account => account.Id, account => account.Name, cancellationToken);
        return tasks
            .Select(task => new TeskilatTaskListItem(
                task.Id,
                task.Title,
                task.Body,
                names.GetValueOrDefault(task.AssigneeAccountId, string.Empty)))
            .ToList();
    }

    public async Task<TeskilatTaskView?> OpenAsync(
        TeskilatAccount viewer,
        int taskId,
        CancellationToken cancellationToken = default)
    {
        var task = await Visible(viewer).FirstOrDefaultAsync(item => item.Id == taskId, cancellationToken);
        if (task is null)
        {
            return null;
        }

        var assigneeName = await db.TeskilatAccounts.AsNoTracking()
            .Where(account => account.Id == task.AssigneeAccountId)
            .Select(account => account.Name)
            .FirstOrDefaultAsync(cancellationToken);
        return new TeskilatTaskView(task.Id, task.Title, task.Body, assigneeName ?? string.Empty);
    }

    public async Task<TeskilatTaskCommandResult> AssignAsync(
        TeskilatAccount actor,
        int assigneeId,
        string? title,
        string? body,
        CancellationToken cancellationToken = default)
    {
        if (actor.Rank != TeskilatRank.Parent)
        {
            return TeskilatTaskCommandResult.NotAllowed();
        }

        var heading = title?.Trim() ?? string.Empty;
        var text = body?.Trim() ?? string.Empty;
        if (heading.Length == 0)
        {
            return TeskilatTaskCommandResult.Fail("Başlık zorunludur.");
        }

        if (heading.Length > MaxTitleLength)
        {
            return TeskilatTaskCommandResult.Fail("Başlık en fazla 200 karakter olabilir.");
        }

        if (text.Length == 0)
        {
            return TeskilatTaskCommandResult.Fail("Metin zorunludur.");
        }

        if (text.Length > MaxBodyLength)
        {
            return TeskilatTaskCommandResult.Fail("Metin en fazla 2000 karakter olabilir.");
        }

        var assigneeIsChild = await db.TeskilatAccounts
            .AnyAsync(account => account.Id == assigneeId && account.Rank == TeskilatRank.Child, cancellationToken);
        if (!assigneeIsChild)
        {
            return TeskilatTaskCommandResult.Fail("Görev yalnız bir ilçe teşkilatına verilir.");
        }

        var task = new TeskilatTask
        {
            AssigneeAccountId = assigneeId,
            Title = heading,
            Body = text,
        };
        db.TeskilatTasks.Add(task);
        await db.SaveChangesAsync(cancellationToken);
        return TeskilatTaskCommandResult.Ok(task.Id);
    }

    // Görev kaydında bitiş alanı yok; silinmemiş her görev aktiftir.
    public async Task<TeskilatBoardDistricts> GetBoardDistrictsAsync(CancellationToken cancellationToken = default)
    {
        var districts = ManisaDistrictCatalog.All
            .Select(entry => new TeskilatBoardDistrict(entry.Name, entry.Slug))
            .ToList();
        var assigneeIds = await db.TeskilatTasks.AsNoTracking()
            .Select(task => task.AssigneeAccountId)
            .Distinct()
            .ToListAsync(cancellationToken);
        if (assigneeIds.Count == 0)
        {
            return new TeskilatBoardDistricts([], districts);
        }

        var accounts = await db.TeskilatAccounts.AsNoTracking()
            .Where(account => assigneeIds.Contains(account.Id))
            .Select(account => new { account.Name, account.DistrictId })
            .ToListAsync(cancellationToken);
        var districtIds = accounts
            .Where(account => account.DistrictId != null)
            .Select(account => account.DistrictId!.Value)
            .Distinct()
            .ToArray();
        var linked = await db.Districts.AsNoTracking()
            .Where(district => districtIds.Contains(district.Id))
            .Select(district => new { district.Id, district.Name, district.Slug })
            .ToListAsync(cancellationToken);
        var byId = linked.ToDictionary(district => district.Id);
        var compare = StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), ignoreCase: true);
        var connected = districts.Where(district => accounts.Any(account =>
        {
            if (compare.Equals(account.Name, district.Name))
            {
                return true;
            }

            if (account.DistrictId is not int id || !byId.TryGetValue(id, out var match))
            {
                return false;
            }

            return string.Equals(match.Slug, district.Slug, StringComparison.OrdinalIgnoreCase)
                || compare.Equals(match.Name, district.Name);
        })).ToList();
        return new TeskilatBoardDistricts(connected, districts);
    }

    private IQueryable<TeskilatTask> Visible(TeskilatAccount viewer)
    {
        var query = db.TeskilatTasks.AsNoTracking();
        if (viewer.Rank == TeskilatRank.Parent)
        {
            return query;
        }

        return query.Where(task => task.AssigneeAccountId == viewer.Id);
    }
}
