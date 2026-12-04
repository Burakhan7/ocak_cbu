using System.Globalization;
using Microsoft.EntityFrameworkCore;
using UOM.Domain.Entities;
using UOM.Domain.Enums;
using UOM.Infrastructure.Persistence;
using UOM.Infrastructure.Persistence.Seed;

namespace UOM.Infrastructure.Identity;

public sealed record TeskilatTaskListItem(
    int Id,
    string Title,
    string Body,
    string AssigneeName,
    TeskilatTaskProgress Progress);

public sealed record TeskilatTaskView(
    int Id,
    string Title,
    string Body,
    string AssigneeName,
    TeskilatTaskProgress Progress);

public sealed record TeskilatTaskChildOption(int Id, string Name);

public sealed record TeskilatBoardCable(string Title, TeskilatTaskProgress Progress);

public sealed record TeskilatDistrictTask(int Id, string Title, TeskilatTaskProgress Progress);

public sealed record TeskilatBoardDistrict(
    string Name,
    string Slug,
    IReadOnlyList<TeskilatBoardCable> Cables,
    int? AccountId);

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
                names.GetValueOrDefault(task.AssigneeAccountId, string.Empty),
                task.Progress))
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
        return new TeskilatTaskView(task.Id, task.Title, task.Body, assigneeName ?? string.Empty, task.Progress);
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
            Progress = TeskilatTaskProgress.Verildi,
        };
        db.TeskilatTasks.Add(task);
        await db.SaveChangesAsync(cancellationToken);
        return TeskilatTaskCommandResult.Ok(task.Id);
    }

    public async Task<TeskilatTaskCommandResult> SetProgressAsync(
        TeskilatAccount actor,
        int taskId,
        TeskilatTaskProgress progress,
        CancellationToken cancellationToken = default)
    {
        if (actor.Rank != TeskilatRank.Parent)
        {
            return TeskilatTaskCommandResult.NotAllowed();
        }

        if (!Enum.IsDefined(progress))
        {
            return TeskilatTaskCommandResult.Fail("İlerleme Verildi, Sürüyor veya Bitti olabilir.");
        }

        var task = await db.TeskilatTasks.FirstOrDefaultAsync(item => item.Id == taskId, cancellationToken);
        if (task is null)
        {
            return TeskilatTaskCommandResult.Fail("Görev bulunamadı.");
        }

        task.Progress = progress;
        await db.SaveChangesAsync(cancellationToken);
        return TeskilatTaskCommandResult.Ok(task.Id);
    }

    public async Task<IReadOnlyList<TeskilatDistrictTask>> ListForAssigneeAsync(
        int assigneeId,
        CancellationToken cancellationToken = default)
    {
        return await db.TeskilatTasks.AsNoTracking()
            .Where(task => task.AssigneeAccountId == assigneeId && task.Progress != TeskilatTaskProgress.Bitti)
            .OrderByDescending(task => task.CreatedAtUtc)
            .ThenByDescending(task => task.Id)
            .Select(task => new TeskilatDistrictTask(task.Id, task.Title, task.Progress))
            .ToListAsync(cancellationToken);
    }

    public Task<bool> AssigneeOwnsAsync(
        int assigneeId,
        int taskId,
        CancellationToken cancellationToken = default) =>
        db.TeskilatTasks.AnyAsync(
            task => task.Id == taskId && task.AssigneeAccountId == assigneeId,
            cancellationToken);

    // Biten görev panodan iner. Verildi ve Sürüyor kablo olarak kalır.
    public async Task<TeskilatBoardDistricts> GetBoardDistrictsAsync(CancellationToken cancellationToken = default)
    {
        var compare = StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), ignoreCase: true);
        var children = await db.TeskilatAccounts.AsNoTracking()
            .Where(account => account.Rank == TeskilatRank.Child)
            .Select(account => new { account.Id, account.Name, account.DistrictId })
            .ToListAsync(cancellationToken);
        var childDistrictIds = children
            .Where(account => account.DistrictId != null)
            .Select(account => account.DistrictId!.Value)
            .Distinct()
            .ToArray();
        var childLinks = await db.Districts.AsNoTracking()
            .Where(district => childDistrictIds.Contains(district.Id))
            .Select(district => new { district.Id, district.Name, district.Slug })
            .ToListAsync(cancellationToken);
        var childById = childLinks.ToDictionary(
            district => district.Id,
            district => new DistrictMatch(district.Id, district.Name, district.Slug));
        var districts = new List<TeskilatBoardDistrict>();
        foreach (var entry in ManisaDistrictCatalog.All)
        {
            var shell = new TeskilatBoardDistrict(entry.Name, entry.Slug, [], null);
            var child = children.FirstOrDefault(account => Matches(account.Name, account.DistrictId, shell, childById, compare));
            districts.Add(child is null ? shell : shell with { AccountId = child.Id });
        }

        var rows = await db.TeskilatTasks.AsNoTracking()
            .Where(task => task.Progress != TeskilatTaskProgress.Bitti)
            .OrderByDescending(task => task.CreatedAtUtc)
            .ThenByDescending(task => task.Id)
            .Select(task => new { task.Title, task.Progress, task.AssigneeAccountId })
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return new TeskilatBoardDistricts([], districts);
        }

        var cablesByAccount = rows
            .GroupBy(task => task.AssigneeAccountId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<TeskilatBoardCable>)group
                    .Select(task => new TeskilatBoardCable(task.Title, task.Progress))
                    .ToList());
        var assigneeIds = cablesByAccount.Keys.ToArray();
        var accounts = await db.TeskilatAccounts.AsNoTracking()
            .Where(account => assigneeIds.Contains(account.Id))
            .Select(account => new { account.Id, account.Name, account.DistrictId })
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
        var byId = linked.ToDictionary(
            district => district.Id,
            district => new DistrictMatch(district.Id, district.Name, district.Slug));
        var connected = new List<TeskilatBoardDistrict>();
        foreach (var district in districts)
        {
            var cables = new List<TeskilatBoardCable>();
            foreach (var account in accounts)
            {
                if (!Matches(account.Name, account.DistrictId, district, byId, compare))
                {
                    continue;
                }

                if (cablesByAccount.TryGetValue(account.Id, out var own))
                {
                    cables.AddRange(own);
                }
            }

            if (cables.Count > 0)
            {
                connected.Add(district with { Cables = cables });
            }
        }

        return new TeskilatBoardDistricts(connected, districts);
    }

    private static bool Matches(
        string accountName,
        int? districtId,
        TeskilatBoardDistrict district,
        IReadOnlyDictionary<int, DistrictMatch> byId,
        StringComparer compare)
    {
        if (compare.Equals(accountName, district.Name))
        {
            return true;
        }

        if (districtId is not int id || !byId.TryGetValue(id, out var match))
        {
            return false;
        }

        return string.Equals(match.Slug, district.Slug, StringComparison.OrdinalIgnoreCase)
            || compare.Equals(match.Name, district.Name);
    }

    private sealed record DistrictMatch(int Id, string Name, string Slug);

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
