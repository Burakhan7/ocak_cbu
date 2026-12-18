using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using UOM.Application.Abstractions;
using UOM.Domain.Entities;
using UOM.Domain.Enums;
using UOM.Infrastructure.Persistence;

namespace UOM.Infrastructure.Identity;

public sealed record TeskilatThreadListItem(int Id, string Title, string LastBody);

public sealed record TeskilatMessageLine(
    string SenderName,
    string Body,
    int Id = 0,
    string? AttachmentKind = null,
    string? AttachmentFileName = null,
    string? AttachmentContentType = null);

public sealed record TeskilatThreadView(
    int Id,
    string Title,
    bool CanReply,
    IReadOnlyList<TeskilatMessageLine> Messages);

public sealed record TeskilatRecipientOption(int Id, string Name);

public sealed record TeskilatArchiveRow(
    int TaskId,
    string DistrictName,
    string Title,
    DateTime StartedAtUtc = default,
    DateTime FinishedAtUtc = default,
    int MessageCount = 0);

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

public sealed record TeskilatDialogLineData(
    string SenderName,
    string Body,
    DateTime SentAtUtc,
    bool Own,
    int Id = 0,
    string? AttachmentKind = null,
    string? AttachmentFileName = null,
    string? AttachmentContentType = null);

public sealed record TeskilatLiveDialogData(
    int Id,
    string Title,
    TeskilatTaskProgress Progress,
    IReadOnlyList<TeskilatDialogLineData> Messages,
    DateTime CreatedAtUtc,
    bool Suspended = false,
    DateOnly? DueOn = null,
    int Unread = 0);

public sealed record TeskilatArchiveDialogData(
    int Id,
    string Title,
    DateTime CompletedAtUtc,
    string Preview,
    TeskilatTaskProgress Progress,
    IReadOnlyList<TeskilatDialogLineData> Messages,
    DateOnly? DueOn = null);

public sealed record TeskilatDistrictDialogData(
    string Slug,
    IReadOnlyList<TeskilatLiveDialogData> Live,
    IReadOnlyList<TeskilatArchiveDialogData> Archive);

public sealed record TeskilatStoredLine(
    string SenderName,
    string Body,
    DateTime SentAtUtc,
    int Id = 0,
    string? AttachmentKind = null,
    string? AttachmentFileName = null,
    string? AttachmentContentType = null);

public sealed class TeskilatMessageService(
    AppDbContext db,
    TeskilatSendPolicy policy,
    IFileStorage storage,
    IClock clock,
    IConfiguration configuration)
{
    private readonly long _maxImageBytes = configuration.GetValue("Storage:MaxImageMb", 10) * 1024L * 1024L;

    private readonly long _maxFileBytes = configuration.GetValue("Storage:MaxFileMb", 25) * 1024L * 1024L;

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

        return await AppendAsync(sender, recipientId, thread, body!.Trim(), null, cancellationToken);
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
            .Select(task => new
            {
                task.Id,
                task.Title,
                task.AssigneeAccountId,
                task.CreatedAtUtc,
                task.UpdatedAtUtc,
            })
            .ToListAsync(cancellationToken);
        if (tasks.Count == 0)
        {
            return [];
        }

        var ids = tasks.Select(task => task.Id).ToArray();
        var counts = await (
            from thread in db.TeskilatThreads.AsNoTracking()
            where thread.TaskId != null && ids.Contains(thread.TaskId.Value)
            join message in db.TeskilatMessages.AsNoTracking() on thread.Id equals message.ThreadId
            group message by thread.TaskId
            into bucket
            select new { TaskId = bucket.Key, Count = bucket.Count() }).ToListAsync(cancellationToken);
        var countByTask = counts.ToDictionary(item => item.TaskId ?? 0, item => item.Count);
        var names = await NamesAsync(cancellationToken);
        return tasks
            .Select(task => new TeskilatArchiveRow(
                task.Id,
                names.GetValueOrDefault(task.AssigneeAccountId, string.Empty),
                task.Title,
                task.CreatedAtUtc,
                task.UpdatedAtUtc ?? task.CreatedAtUtc,
                countByTask.GetValueOrDefault(task.Id)))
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
        TeskilatAttachmentUpload? attachment = null,
        CancellationToken cancellationToken = default)
    {
        var text = NormalizeBody(body, attachment is not null, out var invalid);
        if (invalid is not null)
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

        var counterpart = await CounterpartIdAsync(sender, task, cancellationToken);
        if (counterpart is not int recipientId || !await policy.CanSendAsync(sender.Id, recipientId, cancellationToken))
        {
            return TeskilatMessageCommandResult.Fail("Bu teşkilata yazılamaz.");
        }

        SavedAttachment? saved = null;
        if (attachment is not null)
        {
            var stored = await SaveAttachmentAsync(attachment, cancellationToken);
            if (stored.Error is not null)
            {
                return stored.Error;
            }

            saved = stored.File;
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

        var result = await AppendAsync(sender, recipientId, thread, text, saved, cancellationToken);
        if (result.Succeeded)
        {
            await MarkRunningAsync(task, thread.Id, cancellationToken);
        }

        return result;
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
                message.Body,
                message.Id,
                message.AttachmentKind,
                message.AttachmentFileName,
                message.AttachmentContentType))
            .ToList();
    }

    public async Task<TeskilatAttachmentContent?> OpenAttachmentAsync(
        TeskilatAccount viewer,
        int messageId,
        CancellationToken cancellationToken = default)
    {
        var message = await db.TeskilatMessages.AsNoTracking()
            .Where(item => item.Id == messageId)
            .Select(item => new
            {
                item.ThreadId,
                item.AttachmentPath,
                item.AttachmentFileName,
                item.AttachmentContentType,
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (message is null
            || !TeskilatAttachmentInspector.OwnedPath(message.AttachmentPath)
            || string.IsNullOrEmpty(message.AttachmentContentType))
        {
            return null;
        }

        var thread = await db.TeskilatThreads.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == message.ThreadId, cancellationToken);
        if (thread is null)
        {
            return null;
        }

        if (viewer.Rank != TeskilatRank.Parent && !CanParticipate(viewer, thread))
        {
            return null;
        }

        var path = message.AttachmentPath!.Replace('\\', '/');
        if (!storage.Exists(path))
        {
            return null;
        }

        var contentType = message.AttachmentContentType;
        return new TeskilatAttachmentContent(
            File.OpenRead(storage.GetAbsolutePath(path)),
            contentType,
            message.AttachmentFileName ?? "dosya",
            TeskilatAttachmentInspector.Inline(contentType));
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
        await PromoteRunningAsync(accountIds, cancellationToken);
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
                task.UpdatedAtUtc,
                task.Suspended,
                task.DueOn))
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
                    message.Id,
                    message.SenderAccountId,
                    message.Body,
                    message.CreatedAtUtc,
                    message.AttachmentKind,
                    message.AttachmentFileName,
                    message.AttachmentContentType))
                .ToListAsync(cancellationToken);
        }

        var seenAt = new Dictionary<int, DateTime>();
        if (taskIds.Length > 0)
        {
            var seenRows = await db.TeskilatTaskSeens.AsNoTracking()
                .Where(item => item.ViewerAccountId == viewerId && taskIds.Contains(item.TaskId))
                .Select(item => new { item.TaskId, item.SeenAtUtc })
                .ToListAsync(cancellationToken);
            foreach (var row in seenRows)
            {
                seenAt[row.TaskId] = row.SeenAtUtc;
            }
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
                        message.SenderAccountId == viewerId,
                        message.Id,
                        message.AttachmentKind,
                        message.AttachmentFileName,
                        message.AttachmentContentType))
                    .ToList());

        IReadOnlyList<TeskilatDialogLineData> Lines(int taskId) =>
            threadByTask.TryGetValue(taskId, out var threadId) && linesByThread.TryGetValue(threadId, out var lines)
                ? lines
                : [];

        int UnreadCount(int taskId)
        {
            if (!threadByTask.TryGetValue(taskId, out var threadId))
            {
                return 0;
            }

            var hasSeen = seenAt.TryGetValue(taskId, out var seen);
            var count = 0;
            foreach (var message in messageRows)
            {
                if (message.ThreadId != threadId || message.SenderAccountId == viewerId)
                {
                    continue;
                }

                if (!hasSeen || message.CreatedAtUtc > seen)
                {
                    count++;
                }
            }

            return count;
        }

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
                .Select(task => new TeskilatLiveDialogData(task.Id, task.Title, task.Progress, Lines(task.Id), task.CreatedAtUtc, task.Suspended, task.DueOn, UnreadCount(task.Id)))
                .ToList();
            var archive = own
                .Where(task => task.Progress == TeskilatTaskProgress.Bitti)
                .OrderByDescending(task => task.UpdatedAtUtc ?? task.CreatedAtUtc)
                .ThenByDescending(task => task.Id)
                .Select(task =>
                {
                    var threadLines = Lines(task.Id);
                    var preview = PreviewOf(threadLines);
                    return new TeskilatArchiveDialogData(
                        task.Id,
                        task.Title,
                        task.UpdatedAtUtc ?? task.CreatedAtUtc,
                        preview,
                        task.Progress,
                        threadLines,
                        task.DueOn);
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
            .Select(item => new
            {
                item.Id,
                item.SenderAccountId,
                item.Body,
                item.CreatedAtUtc,
                item.AttachmentKind,
                item.AttachmentFileName,
                item.AttachmentContentType,
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (message is null)
        {
            return null;
        }

        var names = await NamesAsync(cancellationToken);
        return new TeskilatStoredLine(
            names.GetValueOrDefault(message.SenderAccountId, string.Empty),
            message.Body,
            message.CreatedAtUtc,
            message.Id,
            message.AttachmentKind,
            message.AttachmentFileName,
            message.AttachmentContentType);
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

    private static string PreviewOf(IReadOnlyList<TeskilatDialogLineData> lines)
    {
        if (lines.Count == 0)
        {
            return string.Empty;
        }

        var last = lines[^1];
        var text = ShortPreview(last.Body);
        if (text.Length > 0)
        {
            return text;
        }

        if (last.AttachmentKind == TeskilatAttachmentKind.Voice)
        {
            return "Ses kaydı";
        }

        return last.AttachmentFileName ?? string.Empty;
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

        return await AppendAsync(sender, recipientId, thread, body!.Trim(), null, cancellationToken);
    }

    private async Task MarkRunningAsync(TeskilatTask task, int threadId, CancellationToken cancellationToken)
    {
        if (task.Suspended || task.Progress != TeskilatTaskProgress.Verildi)
        {
            return;
        }

        if (!await BothSidesWroteAsync(threadId, task.AssigneeAccountId, cancellationToken))
        {
            return;
        }

        task.Progress = TeskilatTaskProgress.Suruyor;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task PromoteRunningAsync(IReadOnlyCollection<int> assigneeIds, CancellationToken cancellationToken)
    {
        if (assigneeIds.Count == 0)
        {
            return;
        }

        var open = await db.TeskilatTasks
            .Where(task => assigneeIds.Contains(task.AssigneeAccountId)
                && !task.Suspended
                && task.Progress == TeskilatTaskProgress.Verildi)
            .ToListAsync(cancellationToken);
        if (open.Count == 0)
        {
            return;
        }

        var taskIds = open.Select(task => task.Id).ToArray();
        var threads = await db.TeskilatThreads.AsNoTracking()
            .Where(thread => thread.TaskId != null && taskIds.Contains(thread.TaskId.Value))
            .Select(thread => new { thread.Id, TaskId = thread.TaskId!.Value })
            .ToListAsync(cancellationToken);
        if (threads.Count == 0)
        {
            return;
        }

        var threadIds = threads.Select(thread => thread.Id).ToArray();
        var senders = await db.TeskilatMessages.AsNoTracking()
            .Where(message => threadIds.Contains(message.ThreadId))
            .Select(message => new { message.ThreadId, message.SenderAccountId })
            .Distinct()
            .ToListAsync(cancellationToken);
        var byThread = senders
            .GroupBy(item => item.ThreadId)
            .ToDictionary(group => group.Key, group => group.Select(item => item.SenderAccountId).ToHashSet());
        var changed = false;
        foreach (var task in open)
        {
            var threadId = threads.FirstOrDefault(item => item.TaskId == task.Id)?.Id;
            if (threadId is not int id
                || !byThread.TryGetValue(id, out var who)
                || !who.Contains(task.AssigneeAccountId)
                || !who.Any(senderId => senderId != task.AssigneeAccountId))
            {
                continue;
            }

            task.Progress = TeskilatTaskProgress.Suruyor;
            changed = true;
        }

        if (changed)
        {
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task<bool> BothSidesWroteAsync(int threadId, int assigneeId, CancellationToken cancellationToken)
    {
        var senders = await db.TeskilatMessages.AsNoTracking()
            .Where(message => message.ThreadId == threadId)
            .Select(message => message.SenderAccountId)
            .Distinct()
            .ToListAsync(cancellationToken);
        return senders.Contains(assigneeId) && senders.Any(id => id != assigneeId);
    }

    private async Task<TeskilatMessageCommandResult> AppendAsync(
        TeskilatAccount sender,
        int recipientId,
        TeskilatThread thread,
        string text,
        SavedAttachment? attachment,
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
            AttachmentKind = attachment?.Kind,
            AttachmentPath = attachment?.Path,
            AttachmentFileName = attachment?.FileName,
            AttachmentContentType = attachment?.ContentType,
        });
        await db.SaveChangesAsync(cancellationToken);
        return TeskilatMessageCommandResult.Ok(thread.Id);
    }

    public async Task<bool> MarkTaskSeenAsync(
        TeskilatAccount viewer,
        int taskId,
        CancellationToken cancellationToken = default)
    {
        var task = await db.TeskilatTasks.AsNoTracking()
            .Where(item => item.Id == taskId)
            .Select(item => new { item.AssigneeAccountId })
            .FirstOrDefaultAsync(cancellationToken);
        if (task is null)
        {
            return false;
        }

        if (viewer.Rank != TeskilatRank.Parent && task.AssigneeAccountId != viewer.Id)
        {
            return false;
        }

        var seen = await db.TeskilatTaskSeens
            .FirstOrDefaultAsync(item => item.ViewerAccountId == viewer.Id && item.TaskId == taskId, cancellationToken);
        var now = clock.UtcNow;
        if (seen is null)
        {
            db.TeskilatTaskSeens.Add(new TeskilatTaskSeen
            {
                ViewerAccountId = viewer.Id,
                TaskId = taskId,
                SeenAtUtc = now,
            });
        }
        else
        {
            seen.SeenAtUtc = now;
        }

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task<int?> CounterpartIdAsync(
        TeskilatAccount sender,
        TeskilatTask task,
        CancellationToken cancellationToken)
    {
        if (sender.Id != task.AssigneeAccountId)
        {
            return task.AssigneeAccountId;
        }

        return await db.TeskilatAccounts.AsNoTracking()
            .Where(account => account.Rank == TeskilatRank.Parent)
            .Select(account => (int?)account.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static string NormalizeBody(string? body, bool hasAttachment, out TeskilatMessageCommandResult? error)
    {
        var text = body?.Trim() ?? string.Empty;
        if (text.Length == 0 && !hasAttachment)
        {
            error = TeskilatMessageCommandResult.Fail("İleti boş olamaz.");
            return string.Empty;
        }

        if (text.Length > MaxBodyLength)
        {
            error = TeskilatMessageCommandResult.Fail("İleti en fazla 2000 karakter olabilir.");
            return string.Empty;
        }

        error = null;
        return text;
    }

    private async Task<(SavedAttachment? File, TeskilatMessageCommandResult? Error)> SaveAttachmentAsync(
        TeskilatAttachmentUpload upload,
        CancellationToken cancellationToken)
    {
        if (upload.Length <= 0)
        {
            return (null, TeskilatMessageCommandResult.Fail("Dosya boş olamaz."));
        }

        if (upload.Length > _maxFileBytes)
        {
            return (null, TeskilatMessageCommandResult.Fail("Dosya boyutu sınırı aşıldı."));
        }

        var stream = upload.Content;
        if (!stream.CanSeek)
        {
            var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken);
            buffer.Position = 0;
            stream = buffer;
        }

        var header = new byte[16];
        var read = await stream.ReadAsync(header.AsMemory(0, header.Length), cancellationToken);
        stream.Position = 0;
        var checkedFile = TeskilatAttachmentInspector.Inspect(header.AsSpan(0, read), upload.Kind);
        if (checkedFile is null)
        {
            return (null, TeskilatMessageCommandResult.Fail(
                upload.Kind == TeskilatAttachmentKind.Voice ? "Ses kaydı geçersiz." : "Geçersiz dosya türü."));
        }

        if (TeskilatAttachmentInspector.IsImage(checkedFile.ContentType) && upload.Length > _maxImageBytes)
        {
            return (null, TeskilatMessageCommandResult.Fail("Dosya boyutu sınırı aşıldı."));
        }

        var folder = $"teskilat/{clock.UtcNow:yyyy/MM}";
        var relativePath = $"{folder}/{Guid.NewGuid():N}{checkedFile.Extension}";
        await storage.SaveAsync(stream, relativePath, cancellationToken);
        return (new SavedAttachment(
            upload.Kind,
            relativePath,
            TeskilatAttachmentInspector.DisplayName(upload.FileName, upload.Kind),
            checkedFile.ContentType), null);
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

    private sealed record SavedAttachment(string Kind, string Path, string FileName, string ContentType);

    private sealed record DialogTaskRow(
        int Id,
        string Title,
        TeskilatTaskProgress Progress,
        int AssigneeAccountId,
        DateTime CreatedAtUtc,
        DateTime? UpdatedAtUtc,
        bool Suspended,
        DateOnly? DueOn);

    private sealed record DialogThreadRow(int Id, int TaskId);

    private sealed record DialogMessageRow(
        int ThreadId,
        int Id,
        int SenderAccountId,
        string Body,
        DateTime CreatedAtUtc,
        string? AttachmentKind,
        string? AttachmentFileName,
        string? AttachmentContentType);
}
