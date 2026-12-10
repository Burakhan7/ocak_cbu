using System.Globalization;
using Microsoft.EntityFrameworkCore;
using UOM.Domain.Entities;
using UOM.Domain.Enums;
using UOM.Infrastructure.Persistence;

namespace UOM.Infrastructure.Identity;

public sealed record TeskilatThreadListItem(int Id, string Title, string LastBody);

public sealed record TeskilatMessageLine(string SenderName, string Body);

public sealed record TeskilatThreadView(
    int Id,
    string Title,
    bool CanReply,
    IReadOnlyList<TeskilatMessageLine> Messages);

public sealed record TeskilatRecipientOption(int Id, string Name);

public sealed record TeskilatArchiveRow(int TaskId, string DistrictName, string Title);

public sealed record TeskilatArchiveThread(
    int TaskId,
    string DistrictName,
    string Title,
    IReadOnlyList<TeskilatMessageLine> Messages);

public sealed record TeskilatMessageCommandResult(bool Succeeded, bool Hidden, int? ThreadId, string? Error)
{
    public static TeskilatMessageCommandResult Ok(int threadId) => new(true, false, threadId, null);

    public static TeskilatMessageCommandResult Fail(string error) => new(false, false, null, error);

    public static TeskilatMessageCommandResult NotVisible() => new(false, true, null, null);
}

public sealed record TeskilatDialogLineData(string SenderName, string Body, DateTime SentAtUtc, bool Own);

public sealed record TeskilatLiveDialogData(
    int Id,
    string Title,
    TeskilatTaskProgress Progress,
    IReadOnlyList<TeskilatDialogLineData> Messages);

public sealed record TeskilatArchiveDialogData(
    int Id,
    string Title,
    DateTime CompletedAtUtc,
    string Preview,
    TeskilatTaskProgress Progress,
    IReadOnlyList<TeskilatDialogLineData> Messages);

public sealed record TeskilatDistrictDialogData(
    string Slug,
    IReadOnlyList<TeskilatLiveDialogData> Live,
    IReadOnlyList<TeskilatArchiveDialogData> Archive);

public sealed record TeskilatStoredLine(string SenderName, string Body, DateTime SentAtUtc);

public sealed class TeskilatMessageService(AppDbContext db, TeskilatSendPolicy policy)
{
    public const int MaxBodyLength = 2000;

    public async Task<IReadOnlyList<TeskilatRecipientOption>> RecipientsAsync(
        TeskilatAccount sender,
        CancellationToken cancellationToken = default)
    {
        var accounts = await db.TeskilatAccounts.AsNoTracking()
            .Where(account => account.Id != sender.Id)
            .Select(account => new { account.Id, account.Name })
            .ToListAsync(cancellationToken);
        var allowed = new List<TeskilatRecipientOption>();
        foreach (var account in accounts)
        {
            if (await policy.CanSendAsync(sender.Id, account.Id, cancellationToken))
            {
                allowed.Add(new TeskilatRecipientOption(account.Id, account.Name));
            }
        }

        var compare = StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), ignoreCase: true);
        return allowed.OrderBy(account => account.Name, compare).ToList();
    }

    public async Task<IReadOnlyList<TeskilatThreadListItem>> ListAsync(
        TeskilatAccount viewer,
        CancellationToken cancellationToken = default)
    {
        var threads = await VisibleThreads(viewer).ToListAsync(cancellationToken);
        if (threads.Count == 0)
        {
            return [];
        }

        var names = await NamesAsync(cancellationToken);
        var ids = threads.Select(thread => thread.Id).ToHashSet();
        var messages = await db.TeskilatMessages.AsNoTracking()
            .Where(message => ids.Contains(message.ThreadId))
            .OrderByDescending(message => message.CreatedAtUtc)
            .ThenByDescending(message => message.Id)
            .ToListAsync(cancellationToken);
        var latest = new Dictionary<int, string>();
        var order = new Dictionary<int, DateTime>();
        foreach (var message in messages)
        {
            if (latest.ContainsKey(message.ThreadId))
            {
                continue;
            }

            latest[message.ThreadId] = message.Body;
            order[message.ThreadId] = message.CreatedAtUtc;
        }

        return threads
            .OrderByDescending(thread => order.GetValueOrDefault(thread.Id))
            .ThenByDescending(thread => thread.Id)
            .Select(thread => new TeskilatThreadListItem(
                thread.Id,
                Title(thread, names, viewer),
                latest.GetValueOrDefault(thread.Id, string.Empty)))
            .ToList();
    }

    public async Task<TeskilatThreadView?> OpenAsync(
        TeskilatAccount viewer,
        int threadId,
        CancellationToken cancellationToken = default)
    {
        var thread = await VisibleThreads(viewer).FirstOrDefaultAsync(item => item.Id == threadId, cancellationToken);
        if (thread is null)
        {
            return null;
        }

        var names = await NamesAsync(cancellationToken);
        var messages = await db.TeskilatMessages.AsNoTracking()
            .Where(message => message.ThreadId == thread.Id)
            .OrderBy(message => message.CreatedAtUtc)
            .ThenBy(message => message.Id)
            .ToListAsync(cancellationToken);
        return new TeskilatThreadView(
            thread.Id,
            Title(thread, names, viewer),
            CanParticipate(viewer, thread),
            messages.Select(message => new TeskilatMessageLine(
                names.GetValueOrDefault(message.SenderAccountId, string.Empty),
                message.Body)).ToList());
    }

    public Task<TeskilatMessageCommandResult> SendAsync(
        TeskilatAccount sender,
        int recipientId,
        string? body,
        CancellationToken cancellationToken = default) =>
        SendCoreAsync(sender, recipientId, body, cancellationToken);

    public async Task<TeskilatMessageCommandResult> ReplyAsync(
        TeskilatAccount sender,
        int threadId,
        string? body,
        CancellationToken cancellationToken = default)
    {
        var thread = await db.TeskilatThreads.FirstOrDefaultAsync(item => item.Id == threadId, cancellationToken);
        if (thread is null || !CanParticipate(sender, thread))
        {
            return TeskilatMessageCommandResult.NotVisible();
        }

        var recipientId = sender.Id == thread.LowAccountId ? thread.HighAccountId : thread.LowAccountId;
        if (InvalidBody(body) is { } invalid)
        {
            return invalid;
        }

        if (thread.TaskId is int taskId && await ArchivedTaskAsync(taskId, cancellationToken))
        {
            return TeskilatMessageCommandResult.Fail("Arşivlenen yazışmaya yazılamaz.");
        }

        return await AppendAsync(sender, recipientId, thread, body!.Trim(), cancellationToken);
    }

    public async Task EnsureArchivedThreadsAsync(CancellationToken cancellationToken = default)
    {
        var parentId = await db.TeskilatAccounts.AsNoTracking()
            .Where(account => account.Rank == TeskilatRank.Parent)
            .Select(account => (int?)account.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (parentId is null)
        {
            return;
        }

        var finished = await db.TeskilatTasks
            .Where(task => task.Progress == TeskilatTaskProgress.Bitti)
            .Select(task => new { task.Id, task.AssigneeAccountId })
            .ToListAsync(cancellationToken);
        var existing = await db.TeskilatThreads
            .Where(thread => thread.TaskId != null)
            .Select(thread => thread.TaskId!.Value)
            .ToListAsync(cancellationToken);
        var known = existing.ToHashSet();
        var added = false;
        foreach (var task in finished)
        {
            if (known.Contains(task.Id) || task.AssigneeAccountId == parentId)
            {
                continue;
            }

            db.TeskilatThreads.Add(new TeskilatThread
            {
                LowAccountId = Math.Min(parentId.Value, task.AssigneeAccountId),
                HighAccountId = Math.Max(parentId.Value, task.AssigneeAccountId),
                TaskId = task.Id,
            });
            added = true;
        }

        if (added)
        {
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<IReadOnlyList<TeskilatArchiveRow>> ListArchiveAsync(CancellationToken cancellationToken = default)
    {
        await EnsureArchivedThreadsAsync(cancellationToken);
        var tasks = await db.TeskilatTasks.AsNoTracking()
            .Where(task => task.Progress == TeskilatTaskProgress.Bitti)
            .OrderByDescending(task => task.UpdatedAtUtc)
            .ThenByDescending(task => task.Id)
            .Select(task => new { task.Id, task.Title, task.AssigneeAccountId })
            .ToListAsync(cancellationToken);
        var names = await NamesAsync(cancellationToken);
        return tasks
            .Select(task => new TeskilatArchiveRow(
                task.Id,
                names.GetValueOrDefault(task.AssigneeAccountId, string.Empty),
                task.Title))
            .ToList();
    }

    public async Task<IReadOnlyList<TeskilatArchiveRow>> ListArchiveForAssigneeAsync(
        int assigneeId,
        CancellationToken cancellationToken = default)
    {
        await EnsureArchivedThreadsAsync(cancellationToken);
        var tasks = await db.TeskilatTasks.AsNoTracking()
            .Where(task => task.AssigneeAccountId == assigneeId && task.Progress == TeskilatTaskProgress.Bitti)
            .OrderByDescending(task => task.UpdatedAtUtc)
            .ThenByDescending(task => task.Id)
            .Select(task => new { task.Id, task.Title, task.AssigneeAccountId })
            .ToListAsync(cancellationToken);
        var names = await NamesAsync(cancellationToken);
        return tasks
            .Select(task => new TeskilatArchiveRow(
                task.Id,
                names.GetValueOrDefault(task.AssigneeAccountId, string.Empty),
                task.Title))
            .ToList();
    }

    public async Task<TeskilatArchiveThread?> OpenArchiveAsync(int taskId, CancellationToken cancellationToken = default)
    {
        var task = await db.TeskilatTasks.AsNoTracking()
            .Where(item => item.Id == taskId && item.Progress == TeskilatTaskProgress.Bitti)
            .Select(item => new { item.Id, item.Title, item.AssigneeAccountId })
            .FirstOrDefaultAsync(cancellationToken);
        if (task is null)
        {
            return null;
        }

        await EnsureArchivedThreadsAsync(cancellationToken);
        var names = await NamesAsync(cancellationToken);
        return new TeskilatArchiveThread(
            task.Id,
            names.GetValueOrDefault(task.AssigneeAccountId, string.Empty),
            task.Title,
            await MessagesForTaskAsync(taskId, cancellationToken));
    }

    public async Task<TeskilatMessageCommandResult> SendOnTaskAsync(
        TeskilatAccount sender,
        int taskId,
        string? body,
        CancellationToken cancellationToken = default)
    {
        if (InvalidBody(body) is { } invalid)
        {
            return invalid;
        }

        var task = await db.TeskilatTasks.FirstOrDefaultAsync(item => item.Id == taskId, cancellationToken);
        if (task is null)
        {
            return TeskilatMessageCommandResult.Fail("Görev bulunamadı.");
        }

        if (task.Progress == TeskilatTaskProgress.Bitti)
        {
            return TeskilatMessageCommandResult.Fail("Arşivlenen yazışmaya yazılamaz.");
        }

        var recipientId = task.AssigneeAccountId;
        if (!await policy.CanSendAsync(sender.Id, recipientId, cancellationToken))
        {
            return TeskilatMessageCommandResult.Fail("Bu teşkilata yazılamaz.");
        }

        var low = Math.Min(sender.Id, recipientId);
        var high = Math.Max(sender.Id, recipientId);
        var thread = await db.TeskilatThreads.FirstOrDefaultAsync(item => item.TaskId == taskId, cancellationToken);
        if (thread is null)
        {
            thread = new TeskilatThread
            {
                LowAccountId = low,
                HighAccountId = high,
                TaskId = taskId,
            };
            db.TeskilatThreads.Add(thread);
            await db.SaveChangesAsync(cancellationToken);
        }
        else if (thread.LowAccountId != low || thread.HighAccountId != high)
        {
            return TeskilatMessageCommandResult.Fail("Bu teşkilata yazılamaz.");
        }

        return await AppendAsync(sender, recipientId, thread, body!.Trim(), cancellationToken);
    }

    public async Task<IReadOnlyList<TeskilatMessageLine>> MessagesForTaskAsync(
        int taskId,
        CancellationToken cancellationToken = default)
    {
        var threadId = await db.TeskilatThreads.AsNoTracking()
            .Where(thread => thread.TaskId == taskId)
            .Select(thread => (int?)thread.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (threadId is null)
        {
            return [];
        }

        var names = await NamesAsync(cancellationToken);
        var messages = await db.TeskilatMessages.AsNoTracking()
            .Where(message => message.ThreadId == threadId)
            .OrderBy(message => message.CreatedAtUtc)
            .ThenBy(message => message.Id)
            .ToListAsync(cancellationToken);
        return messages
            .Select(message => new TeskilatMessageLine(
                names.GetValueOrDefault(message.SenderAccountId, string.Empty),
                message.Body))
            .ToList();
    }

    public async Task<IReadOnlyList<TeskilatDistrictDialogData>> DialogsForDistrictsAsync(
        int viewerId,
        IReadOnlyList<(string Slug, int? AccountId)> districts,
        CancellationToken cancellationToken = default)
    {
        var accountIds = districts
            .Where(district => district.AccountId is int)
            .Select(district => district.AccountId!.Value)
            .Distinct()
            .ToArray();
        if (accountIds.Length == 0)
        {
            return districts
                .Select(district => new TeskilatDistrictDialogData(district.Slug, [], []))
                .ToList();
        }

        var tasks = await db.TeskilatTasks.AsNoTracking()
            .Where(task => accountIds.Contains(task.AssigneeAccountId))
            .Select(task => new DialogTaskRow(
                task.Id,
                task.Title,
                task.Progress,
                task.AssigneeAccountId,
                task.CreatedAtUtc,
                task.UpdatedAtUtc))
            .ToListAsync(cancellationToken);
        var taskIds = tasks.Select(task => task.Id).ToArray();
        var threadRows = new List<DialogThreadRow>();
        if (taskIds.Length > 0)
        {
            threadRows = await db.TeskilatThreads.AsNoTracking()
                .Where(thread => thread.TaskId != null && taskIds.Contains(thread.TaskId.Value))
                .Select(thread => new DialogThreadRow(thread.Id, thread.TaskId!.Value))
                .ToListAsync(cancellationToken);
        }

        var threadByTask = new Dictionary<int, int>();
        foreach (var thread in threadRows)
        {
            threadByTask.TryAdd(thread.TaskId, thread.Id);
        }

        var threadIds = threadByTask.Values.Distinct().ToArray();
        var messageRows = new List<DialogMessageRow>();
        if (threadIds.Length > 0)
        {
            messageRows = await db.TeskilatMessages.AsNoTracking()
                .Where(message => threadIds.Contains(message.ThreadId))
                .OrderBy(message => message.CreatedAtUtc)
                .ThenBy(message => message.Id)
                .Select(message => new DialogMessageRow(
                    message.ThreadId,
                    message.SenderAccountId,
                    message.Body,
                    message.CreatedAtUtc))
                .ToListAsync(cancellationToken);
        }

        var names = await NamesAsync(cancellationToken);
        var linesByThread = messageRows
            .GroupBy(message => message.ThreadId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<TeskilatDialogLineData>)group
                    .Select(message => new TeskilatDialogLineData(
                        names.GetValueOrDefault(message.SenderAccountId, string.Empty),
                        message.Body,
                        message.CreatedAtUtc,
                        message.SenderAccountId == viewerId))
                    .ToList());

        IReadOnlyList<TeskilatDialogLineData> Lines(int taskId) =>
            threadByTask.TryGetValue(taskId, out var threadId) && linesByThread.TryGetValue(threadId, out var lines)
                ? lines
                : [];

        var tasksByAccount = tasks
            .GroupBy(task => task.AssigneeAccountId)
            .ToDictionary(group => group.Key, group => group.ToList());
        var result = new List<TeskilatDistrictDialogData>(districts.Count);
        foreach (var district in districts)
        {
            if (district.AccountId is not int accountId || !tasksByAccount.TryGetValue(accountId, out var own))
            {
                result.Add(new TeskilatDistrictDialogData(district.Slug, [], []));
                continue;
            }

            var live = own
                .Where(task => task.Progress != TeskilatTaskProgress.Bitti)
                .OrderByDescending(task => task.CreatedAtUtc)
                .ThenByDescending(task => task.Id)
                .Select(task => new TeskilatLiveDialogData(task.Id, task.Title, task.Progress, Lines(task.Id)))
                .ToList();
            var archive = own
                .Where(task => task.Progress == TeskilatTaskProgress.Bitti)
                .OrderByDescending(task => task.UpdatedAtUtc ?? task.CreatedAtUtc)
                .ThenByDescending(task => task.Id)
                .Select(task =>
                {
                    var threadLines = Lines(task.Id);
                    var preview = threadLines.Count == 0 ? string.Empty : ShortPreview(threadLines[^1].Body);
                    return new TeskilatArchiveDialogData(
                        task.Id,
                        task.Title,
                        task.UpdatedAtUtc ?? task.CreatedAtUtc,
                        preview,
                        task.Progress,
                        threadLines);
                })
                .ToList();
            result.Add(new TeskilatDistrictDialogData(district.Slug, live, archive));
        }

        return result;
    }

    public async Task<TeskilatStoredLine?> LatestMessageAsync(int taskId, CancellationToken cancellationToken = default)
    {
        var threadId = await db.TeskilatThreads.AsNoTracking()
            .Where(thread => thread.TaskId == taskId)
            .Select(thread => (int?)thread.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (threadId is null)
        {
            return null;
        }

        var message = await db.TeskilatMessages.AsNoTracking()
            .Where(item => item.ThreadId == threadId)
            .OrderByDescending(item => item.CreatedAtUtc)
            .ThenByDescending(item => item.Id)
            .Select(item => new { item.SenderAccountId, item.Body, item.CreatedAtUtc })
            .FirstOrDefaultAsync(cancellationToken);
        if (message is null)
        {
            return null;
        }

        var names = await NamesAsync(cancellationToken);
        return new TeskilatStoredLine(
            names.GetValueOrDefault(message.SenderAccountId, string.Empty),
            message.Body,
            message.CreatedAtUtc);
    }

    private static string ShortPreview(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return string.Empty;
        }

        var text = string.Join(' ', body.Split([' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries));
        if (text.Length <= 80)
        {
            return text;
        }

        return text[..77].TrimEnd() + "…";
    }

    private async Task<TeskilatMessageCommandResult> SendCoreAsync(
        TeskilatAccount sender,
        int recipientId,
        string? body,
        CancellationToken cancellationToken)
    {
        if (InvalidBody(body) is { } invalid)
        {
            return invalid;
        }

        if (!await policy.CanSendAsync(sender.Id, recipientId, cancellationToken))
        {
            return TeskilatMessageCommandResult.Fail("Bu teşkilata yazılamaz.");
        }

        var low = Math.Min(sender.Id, recipientId);
        var high = Math.Max(sender.Id, recipientId);
        var thread = await db.TeskilatThreads
            .FirstOrDefaultAsync(
                item => item.LowAccountId == low && item.HighAccountId == high && item.TaskId == null,
                cancellationToken);
        if (thread is null)
        {
            thread = new TeskilatThread
            {
                LowAccountId = low,
                HighAccountId = high,
            };
            db.TeskilatThreads.Add(thread);
            await db.SaveChangesAsync(cancellationToken);
        }

        return await AppendAsync(sender, recipientId, thread, body!.Trim(), cancellationToken);
    }

    private async Task<TeskilatMessageCommandResult> AppendAsync(
        TeskilatAccount sender,
        int recipientId,
        TeskilatThread thread,
        string text,
        CancellationToken cancellationToken)
    {
        if (!await policy.CanSendAsync(sender.Id, recipientId, cancellationToken))
        {
            return TeskilatMessageCommandResult.Fail("Bu teşkilata yazılamaz.");
        }

        db.TeskilatMessages.Add(new TeskilatMessage
        {
            ThreadId = thread.Id,
            SenderAccountId = sender.Id,
            Body = text,
        });
        await db.SaveChangesAsync(cancellationToken);
        return TeskilatMessageCommandResult.Ok(thread.Id);
    }

    private static TeskilatMessageCommandResult? InvalidBody(string? body)
    {
        var text = body?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return TeskilatMessageCommandResult.Fail("İleti boş olamaz.");
        }

        if (text.Length > MaxBodyLength)
        {
            return TeskilatMessageCommandResult.Fail("İleti en fazla 2000 karakter olabilir.");
        }

        return null;
    }

    private IQueryable<TeskilatThread> VisibleThreads(TeskilatAccount viewer)
    {
        var query = db.TeskilatThreads.AsNoTracking().Where(thread => thread.TaskId == null);
        if (viewer.Rank == TeskilatRank.Parent)
        {
            return query;
        }

        return query.Where(thread => thread.LowAccountId == viewer.Id || thread.HighAccountId == viewer.Id);
    }

    private async Task<bool> ArchivedTaskAsync(int taskId, CancellationToken cancellationToken)
    {
        var progress = await db.TeskilatTasks.AsNoTracking()
            .Where(task => task.Id == taskId)
            .Select(task => (TeskilatTaskProgress?)task.Progress)
            .FirstOrDefaultAsync(cancellationToken);
        return progress is null || progress == TeskilatTaskProgress.Bitti;
    }

    private static bool CanParticipate(TeskilatAccount account, TeskilatThread thread) =>
        account.Id == thread.LowAccountId || account.Id == thread.HighAccountId;

    private async Task<Dictionary<int, string>> NamesAsync(CancellationToken cancellationToken) =>
        await db.TeskilatAccounts.AsNoTracking()
            .ToDictionaryAsync(account => account.Id, account => account.Name, cancellationToken);

    private static string Title(TeskilatThread thread, IReadOnlyDictionary<int, string> names, TeskilatAccount viewer)
    {
        names.TryGetValue(thread.LowAccountId, out var lowName);
        names.TryGetValue(thread.HighAccountId, out var highName);
        if (viewer.Id == thread.LowAccountId)
        {
            return highName ?? string.Empty;
        }

        if (viewer.Id == thread.HighAccountId)
        {
            return lowName ?? string.Empty;
        }

        var compare = StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), ignoreCase: true);
        return compare.Compare(lowName, highName) <= 0
            ? $"{lowName} — {highName}"
            : $"{highName} — {lowName}";
    }

    private sealed record DialogTaskRow(
        int Id,
        string Title,
        TeskilatTaskProgress Progress,
        int AssigneeAccountId,
        DateTime CreatedAtUtc,
        DateTime? UpdatedAtUtc);

    private sealed record DialogThreadRow(int Id, int TaskId);

    private sealed record DialogMessageRow(int ThreadId, int SenderAccountId, string Body, DateTime CreatedAtUtc);
}
