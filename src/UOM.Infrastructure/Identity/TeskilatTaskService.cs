using System.Globalization;
using Microsoft.EntityFrameworkCore;
using UOM.Application.Abstractions;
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
    TeskilatTaskProgress Progress,
    DateOnly? DueOn = null,
    bool Suspended = false);

public sealed record TeskilatTaskView(
    int Id,
    string Title,
    string Body,
    string AssigneeName,
    TeskilatTaskProgress Progress,
    DateOnly? DueOn);

public sealed record TeskilatTaskChildOption(int Id, string Name);

public sealed record TeskilatBoardCable(string Title, TeskilatTaskProgress Progress, int TaskId = 0);

public sealed record TeskilatDistrictTask(int Id, string Title, TeskilatTaskProgress Progress);

public sealed record TeskilatBoardDistrict(
    string Name,
    string Slug,
    IReadOnlyList<TeskilatBoardCable> Cables,
    int? AccountId,
    int? SuspendedTaskId = null,
    string? SuspendedTitle = null,
    string? PresidentName = null);

public sealed record TeskilatBoardDistricts(
    IReadOnlyList<TeskilatBoardDistrict> Connected,
    IReadOnlyList<TeskilatBoardDistrict> Districts);

public sealed record TeskilatTaskCommandResult(bool Succeeded, bool Forbidden, int? TaskId, string? Error)
{
    public bool OnBoard { get; init; }

    public TeskilatTaskProgress Progress { get; init; }

    public bool Suspended { get; init; }

    public DateTime? AtUtc { get; init; }

    public IReadOnlyList<int> TaskIds { get; init; } = [];

    public static TeskilatTaskCommandResult Ok(int taskId) => new(true, false, taskId, null) { TaskIds = [taskId] };

    public static TeskilatTaskCommandResult OkMany(IReadOnlyList<int> taskIds) =>
        new(true, false, taskIds.Count > 0 ? taskIds[0] : null, null) { TaskIds = taskIds };

    public static TeskilatTaskCommandResult Fail(string error) => new(false, false, null, error);

    public static TeskilatTaskCommandResult NotAllowed() => new(false, true, null, null);
}

public sealed class TeskilatTaskService(AppDbContext db, IFileStorage storage)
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
                task.Progress,
                task.DueOn,
                task.Suspended))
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
        return new TeskilatTaskView(
            task.Id,
            task.Title,
            task.Body,
            assigneeName ?? string.Empty,
            task.Progress,
            task.DueOn);
    }

    public Task<TeskilatTaskCommandResult> AssignAsync(
        TeskilatAccount actor,
        int assigneeId,
        string? title,
        string? body,
        string? due,
        CancellationToken cancellationToken = default) =>
        AssignManyAsync(actor, [assigneeId], title, body, due, cancellationToken);

    public async Task<TeskilatTaskCommandResult> AssignManyAsync(
        TeskilatAccount actor,
        IReadOnlyList<int> assigneeIds,
        string? title,
        string? body,
        string? due,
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

        if (string.IsNullOrWhiteSpace(due))
        {
            return TeskilatTaskCommandResult.Fail("Son tarih zorunludur.");
        }

        if (!DateOnly.TryParseExact(
                due.Trim(),
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var dueOn))
        {
            return TeskilatTaskCommandResult.Fail("Son tarih geçersiz.");
        }

        var ids = assigneeIds.Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return TeskilatTaskCommandResult.Fail("En az bir ilçe seçin.");
        }

        var children = await db.TeskilatAccounts
            .Where(account => ids.Contains(account.Id) && account.Rank == TeskilatRank.Child)
            .Select(account => account.Id)
            .ToListAsync(cancellationToken);
        if (children.Count != ids.Length)
        {
            return TeskilatTaskCommandResult.Fail("Görev yalnız bir ilçe teşkilatına verilir.");
        }

        var created = new List<TeskilatTask>(ids.Length);
        foreach (var id in ids)
        {
            var task = new TeskilatTask
            {
                AssigneeAccountId = id,
                Title = heading,
                Body = text,
                DueOn = dueOn,
                Progress = TeskilatTaskProgress.Verildi,
            };
            created.Add(task);
            db.TeskilatTasks.Add(task);
        }

        await db.SaveChangesAsync(cancellationToken);
        return TeskilatTaskCommandResult.OkMany(created.Select(task => task.Id).ToArray());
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

        if (progress == TeskilatTaskProgress.Bitti)
        {
            RememberOpenProgress(task);
            task.Suspended = false;
        }

        task.Progress = progress;

        await db.SaveChangesAsync(cancellationToken);
        return TeskilatTaskCommandResult.Ok(task.Id);
    }

    public Task<TeskilatTaskCommandResult> SuspendAsync(
        TeskilatAccount actor,
        int taskId,
        CancellationToken cancellationToken = default) =>
        ChangeWindowAsync(actor, taskId, WindowChange.Suspend, cancellationToken);

    public Task<TeskilatTaskCommandResult> ResumeAsync(
        TeskilatAccount actor,
        int taskId,
        CancellationToken cancellationToken = default) =>
        ChangeWindowAsync(actor, taskId, WindowChange.Resume, cancellationToken);

    public Task<TeskilatTaskCommandResult> FinishAsync(
        TeskilatAccount actor,
        int taskId,
        CancellationToken cancellationToken = default) =>
        ChangeWindowAsync(actor, taskId, WindowChange.Finish, cancellationToken);

    public Task<TeskilatTaskCommandResult> DeleteSuspendedAsync(
        TeskilatAccount actor,
        int taskId,
        CancellationToken cancellationToken = default) =>
        ChangeWindowAsync(actor, taskId, WindowChange.Delete, cancellationToken);

    public Task<TeskilatTaskCommandResult> RestoreArchivedAsync(
        TeskilatAccount actor,
        int taskId,
        CancellationToken cancellationToken = default) =>
        ChangeArchiveAsync(actor, taskId, restore: true, cancellationToken);

    public Task<TeskilatTaskCommandResult> DeleteArchivedAsync(
        TeskilatAccount actor,
        int taskId,
        CancellationToken cancellationToken = default) =>
        ChangeArchiveAsync(actor, taskId, restore: false, cancellationToken);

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

    // Biten görev panodan iner. Kablo bağlı kartta başlık kabloda kalır.
    // Askıdaki her görev kendi kablosuz kartıdır: ilçe adı, altında görev başlığı.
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
        var presidents = await db.Districts.AsNoTracking()
            .Where(district => district.IsActive && district.PresidentName != null && district.PresidentName != "")
            .Select(district => new { district.Slug, district.PresidentName })
            .ToListAsync(cancellationToken);
        var presidentBySlug = presidents
            .GroupBy(district => district.Slug, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().PresidentName, StringComparer.OrdinalIgnoreCase);
        var districts = new List<TeskilatBoardDistrict>();
        foreach (var entry in ManisaDistrictCatalog.All)
        {
            var shell = new TeskilatBoardDistrict(
                entry.Name,
                entry.Slug,
                [],
                null,
                PresidentName: presidentBySlug.GetValueOrDefault(entry.Slug));
            var child = children.FirstOrDefault(account => Matches(account.Name, account.DistrictId, shell, childById, compare));
            districts.Add(child is null ? shell : shell with { AccountId = child.Id });
        }

        var rows = await db.TeskilatTasks.AsNoTracking()
            .Where(task => task.Progress != TeskilatTaskProgress.Bitti)
            .OrderByDescending(task => task.CreatedAtUtc)
            .ThenByDescending(task => task.Id)
            .Select(task => new { task.Id, task.Title, task.Progress, task.AssigneeAccountId, task.Suspended })
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return new TeskilatBoardDistricts([], districts);
        }

        var poolAccounts = rows.Select(task => task.AssigneeAccountId).ToHashSet();
        var cablesByAccount = rows
            .Where(task => !task.Suspended)
            .GroupBy(task => task.AssigneeAccountId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<TeskilatBoardCable>)group
                    .Select(task => new TeskilatBoardCable(task.Title, task.Progress, task.Id))
                    .ToList());
        var suspendedByAccount = rows
            .Where(task => task.Suspended)
            .GroupBy(task => task.AssigneeAccountId)
            .ToDictionary(
                group => group.Key,
                group => group.Select(task => (task.Id, task.Title)).ToList());
        var assigneeIds = poolAccounts.ToArray();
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
            var suspended = new List<(int Id, string Title)>();
            foreach (var account in accounts)
            {
                if (!Matches(account.Name, account.DistrictId, district, byId, compare))
                {
                    continue;
                }

                if (!poolAccounts.Contains(account.Id))
                {
                    continue;
                }

                if (cablesByAccount.TryGetValue(account.Id, out var own))
                {
                    cables.AddRange(own);
                }

                if (suspendedByAccount.TryGetValue(account.Id, out var hung))
                {
                    suspended.AddRange(hung);
                }
            }

            if (cables.Count > 0)
            {
                connected.Add(district with { Cables = cables });
            }

            foreach (var task in suspended)
            {
                connected.Add(district with
                {
                    Cables = [],
                    SuspendedTaskId = task.Id,
                    SuspendedTitle = task.Title,
                });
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

    private enum WindowChange
    {
        Suspend,
        Resume,
        Finish,
        Delete,
    }

    private async Task<TeskilatTaskCommandResult> ChangeWindowAsync(
        TeskilatAccount actor,
        int taskId,
        WindowChange change,
        CancellationToken cancellationToken)
    {
        if (actor.Rank != TeskilatRank.Parent)
        {
            return TeskilatTaskCommandResult.NotAllowed();
        }

        var task = await db.TeskilatTasks.FirstOrDefaultAsync(item => item.Id == taskId, cancellationToken);
        if (task is null)
        {
            return TeskilatTaskCommandResult.Fail("Görev bulunamadı.");
        }

        if (task.Progress == TeskilatTaskProgress.Bitti)
        {
            return TeskilatTaskCommandResult.Fail("Arşivlenen görev değiştirilemez.");
        }

        switch (change)
        {
            case WindowChange.Suspend:
                task.Suspended = true;
                break;
            case WindowChange.Resume:
                if (!task.Suspended)
                {
                    return TeskilatTaskCommandResult.Fail("Görev askıda değil.");
                }

                task.Suspended = false;
                break;
            case WindowChange.Finish:
                if (task.Suspended)
                {
                    return TeskilatTaskCommandResult.Fail("Askıdaki görev önce sürdürülür.");
                }

                RememberOpenProgress(task);
                task.Progress = TeskilatTaskProgress.Bitti;
                task.Suspended = false;
                break;
            case WindowChange.Delete:
                await DeleteThreadAsync(task.Id, cancellationToken);
                task.IsDeleted = true;
                break;
        }

        await db.SaveChangesAsync(cancellationToken);
        var onBoard = change is WindowChange.Suspend or WindowChange.Resume
            || await OthersOnBoardAsync(task.AssigneeAccountId, task.Id, cancellationToken);
        return new TeskilatTaskCommandResult(true, false, task.Id, null)
        {
            OnBoard = onBoard,
            Progress = task.Progress,
            Suspended = task.Suspended,
            AtUtc = task.UpdatedAtUtc ?? task.CreatedAtUtc,
        };
    }

    private async Task<TeskilatTaskCommandResult> ChangeArchiveAsync(
        TeskilatAccount actor,
        int taskId,
        bool restore,
        CancellationToken cancellationToken)
    {
        if (actor.Rank != TeskilatRank.Parent)
        {
            return TeskilatTaskCommandResult.NotAllowed();
        }

        var task = await db.TeskilatTasks.FirstOrDefaultAsync(item => item.Id == taskId, cancellationToken);
        if (task is null)
        {
            return TeskilatTaskCommandResult.Fail("Görev bulunamadı.");
        }

        if (task.Progress != TeskilatTaskProgress.Bitti)
        {
            return TeskilatTaskCommandResult.Fail("Görev arşivde değil.");
        }

        if (restore)
        {
            task.Progress = RestoredProgress(task);
            task.PriorProgress = null;
            task.Suspended = false;
        }
        else
        {
            await DeleteThreadAsync(task.Id, cancellationToken);
            task.IsDeleted = true;
        }

        await db.SaveChangesAsync(cancellationToken);
        var onBoard = restore || await OthersOnBoardAsync(task.AssigneeAccountId, task.Id, cancellationToken);
        return new TeskilatTaskCommandResult(true, false, task.Id, null)
        {
            OnBoard = onBoard,
            Progress = task.Progress,
            Suspended = task.Suspended,
            AtUtc = task.UpdatedAtUtc ?? task.CreatedAtUtc,
        };
    }

    private static void RememberOpenProgress(TeskilatTask task)
    {
        if (task.Progress is TeskilatTaskProgress.Verildi or TeskilatTaskProgress.Suruyor)
        {
            task.PriorProgress = task.Progress;
        }
    }

    private static TeskilatTaskProgress RestoredProgress(TeskilatTask task) =>
        task.PriorProgress is TeskilatTaskProgress.Verildi or TeskilatTaskProgress.Suruyor
            ? task.PriorProgress.Value
            : TeskilatTaskProgress.Verildi;

    private async Task DeleteThreadAsync(int taskId, CancellationToken cancellationToken)
    {
        var thread = await db.TeskilatThreads.FirstOrDefaultAsync(item => item.TaskId == taskId, cancellationToken);
        if (thread is null)
        {
            return;
        }

        var messages = await db.TeskilatMessages
            .Where(message => message.ThreadId == thread.Id)
            .ToListAsync(cancellationToken);
        foreach (var message in messages)
        {
            TryDeleteFile(message.AttachmentPath);
            message.IsDeleted = true;
        }

        thread.IsDeleted = true;
    }

    private void TryDeleteFile(string? relativePath)
    {
        if (!TeskilatAttachmentInspector.OwnedPath(relativePath))
        {
            return;
        }

        var path = relativePath!.Replace('\\', '/');
        if (!storage.Exists(path))
        {
            return;
        }

        var full = storage.GetAbsolutePath(path);
        if (File.Exists(full))
        {
            File.Delete(full);
        }
    }

    private Task<bool> OthersOnBoardAsync(int assigneeId, int taskId, CancellationToken cancellationToken) =>
        db.TeskilatTasks.AnyAsync(
            task => task.AssigneeAccountId == assigneeId
                && task.Id != taskId
                && task.Progress != TeskilatTaskProgress.Bitti,
            cancellationToken);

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
