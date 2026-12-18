using System.ComponentModel.DataAnnotations;
using UOM.Domain.Enums;

namespace UOM.Web.Models;

public sealed class TeskilatLoginViewModel
{
    [Required(ErrorMessage = "Teşkilat adı zorunludur.")]
    [Display(Name = "Teşkilat adı")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Şifre zorunludur.")]
    [DataType(DataType.Password)]
    [Display(Name = "Şifre")]
    public string Password { get; set; } = string.Empty;
}

public sealed class TeskilatHomeViewModel
{
    public string Name { get; set; } = string.Empty;

    public string Rank { get; set; } = string.Empty;

    public bool CanManageAccounts { get; set; }

    public string Monogram { get; set; } = string.Empty;

    public int Active { get; set; }

    public int Running { get; set; }

    public int Given { get; set; }

    public int Late { get; set; }

    public int Hung { get; set; }

    public string LatestTitle { get; set; } = string.Empty;

    public string LatestState { get; set; } = string.Empty;

    public string Slug { get; set; } = string.Empty;

    public IReadOnlyList<TeskilatChildTaskModel> Cards { get; set; } = [];

    public IReadOnlyList<TeskilatBoardDialogModel> Dialogs { get; set; } = [];
}

public sealed class TeskilatChildTaskModel
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string State { get; set; } = string.Empty;

    public string Due { get; set; } = string.Empty;

    public bool Late { get; set; }

    public bool Suspended { get; set; }
}

public sealed class TeskilatChildArchivePageModel
{
    public string Name { get; set; } = string.Empty;

    public string Slug { get; set; } = string.Empty;

    public string Monogram { get; set; } = string.Empty;

    public IReadOnlyList<TeskilatChildArchiveItemModel> Papers { get; set; } = [];

    public IReadOnlyList<TeskilatBoardDialogModel> Dialogs { get; set; } = [];
}

public sealed class TeskilatChildArchiveItemModel
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Finished { get; set; } = string.Empty;

    public int MessageCount { get; set; }
}

public sealed class TeskilatAccountsPageModel
{
    public IReadOnlyList<TeskilatAccountRowModel> Accounts { get; set; } = [];

    public int? ErrorAccountId { get; set; }

    public string? Error { get; set; }

    public TeskilatPermissionsPageModel Permissions { get; set; } = new();
}

public sealed class TeskilatAccountRowModel
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Rank { get; set; } = string.Empty;

    public bool IsOpen { get; set; }

    public bool CanToggle { get; set; }
}

public sealed class TeskilatPermissionsPageModel
{
    public bool ChildToChildEnabled { get; set; }

    public string? OpenDistrict { get; set; }

    public IReadOnlyList<TeskilatPermissionDistrictModel> Districts { get; set; } = [];
}

public sealed class TeskilatPermissionDistrictModel
{
    public string Name { get; set; } = string.Empty;

    public string DialogId { get; set; } = string.Empty;

    public int OpenCount { get; set; }

    public IReadOnlyList<TeskilatPermissionLinkModel> Links { get; set; } = [];
}

public sealed class TeskilatPermissionLinkModel
{
    public string OtherName { get; set; } = string.Empty;

    public int OutId { get; set; }

    public bool OutOpen { get; set; }

    public int InId { get; set; }

    public bool InOpen { get; set; }
}

public sealed class TeskilatMessagesPageModel
{
    public string? Error { get; set; }

    public IReadOnlyList<TeskilatRecipientOptionModel> Recipients { get; set; } = [];

    public IReadOnlyList<TeskilatThreadListItemModel> Threads { get; set; } = [];
}

public sealed class TeskilatRecipientOptionModel
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;
}

public sealed class TeskilatThreadListItemModel
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string LastBody { get; set; } = string.Empty;
}

public sealed class TeskilatThreadPageModel
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public bool CanReply { get; set; }

    public string? Error { get; set; }

    public IReadOnlyList<TeskilatMessageLineModel> Messages { get; set; } = [];
}

public sealed class TeskilatMessageLineModel
{
    public int Id { get; set; }

    public string SenderName { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public string? AttachmentKind { get; set; }

    public string? AttachmentName { get; set; }

    public string? AttachmentContentType { get; set; }
}

public sealed class TeskilatTasksPageModel
{
    public bool CanAssign { get; set; }

    public string? Error { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public string Due { get; set; } = string.Empty;

    public IReadOnlyList<int> SelectedAssigneeIds { get; set; } = [];

    public IReadOnlyList<TeskilatTaskChildModel> Children { get; set; } = [];

    public IReadOnlyList<TeskilatTaskListItemModel> Tasks { get; set; } = [];

    public int? SavedTaskId { get; set; }
}

public sealed class TeskilatTaskChildModel
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;
}

public sealed class TeskilatTaskListItemModel
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public string AssigneeName { get; set; } = string.Empty;

    public TeskilatTaskProgress Progress { get; set; } = TeskilatTaskProgress.Verildi;

    public string Due { get; set; } = string.Empty;

    public bool Late { get; set; }
}

public sealed class TeskilatTaskPageModel
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public string AssigneeName { get; set; } = string.Empty;

    public TeskilatTaskProgress Progress { get; set; } = TeskilatTaskProgress.Verildi;

    public string Due { get; set; } = string.Empty;

    public bool Late { get; set; }

    public string? Error { get; set; }

    public bool CanReply { get; set; }

    public IReadOnlyList<TeskilatMessageLineModel> Messages { get; set; } = [];
}

public sealed class TeskilatBoardPageModel
{
    public string Name { get; set; } = string.Empty;

    public string Rank { get; set; } = string.Empty;

    public string Monogram { get; set; } = string.Empty;

    public string? Error { get; set; }

    public IReadOnlyList<TeskilatBoardDistrictModel> Connected { get; set; } = [];

    public IReadOnlyList<TeskilatBoardDistrictModel> Districts { get; set; } = [];

    public IReadOnlyList<TeskilatBoardDialogModel> Dialogs { get; set; } = [];
}

public sealed class TeskilatBoardDistrictModel
{
    public string Name { get; set; } = string.Empty;

    public string Slug { get; set; } = string.Empty;

    public string Monogram { get; set; } = string.Empty;

    public int? AccountId { get; set; }

    public int ArchiveCount { get; set; }

    public int? SuspendedTaskId { get; set; }

    public string? SuspendedTitle { get; set; }

    public IReadOnlyList<TeskilatBoardCableModel> Cables { get; set; } = [];
}

public sealed class TeskilatBoardDialogModel
{
    public string Slug { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Monogram { get; set; } = string.Empty;

    public string President { get; set; } = string.Empty;

    public int ArchiveCount { get; set; }

    public IReadOnlyList<TeskilatLiveDialogModel> Live { get; set; } = [];

    public IReadOnlyList<TeskilatArchiveDialogModel> Archive { get; set; } = [];
}

public sealed class TeskilatLiveDialogModel
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string State { get; set; } = string.Empty;

    public string Cable { get; set; } = string.Empty;

    public bool Suspended { get; set; }

    // Haritadaki görev kartında gösterilen veriliş günü (gg.aa.yyyy).
    public string Given { get; set; } = string.Empty;

    // Son tarih (gg.aa.yyyy). Eski görevlerde boştur.
    public string Due { get; set; } = string.Empty;

    public bool Late { get; set; }

    // Başkasından gelip bu hesabın henüz açmadığı ileti sayısı.
    public int Unread { get; set; }

    public IReadOnlyList<TeskilatDialogLineModel> Messages { get; set; } = [];
}

public sealed class TeskilatArchiveDialogModel
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Completed { get; set; } = string.Empty;

    public string CompletedAt { get; set; } = string.Empty;

    public string Preview { get; set; } = string.Empty;

    public string State { get; set; } = string.Empty;

    public string Cable { get; set; } = string.Empty;

    public string Due { get; set; } = string.Empty;

    public bool Late { get; set; }

    public IReadOnlyList<TeskilatDialogLineModel> Messages { get; set; } = [];
}

public sealed class TeskilatDialogLineModel
{
    public int Id { get; set; }

    public string Sender { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public string Time { get; set; } = string.Empty;

    public string At { get; set; } = string.Empty;

    public bool Own { get; set; }

    public string Kind { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;
}

public sealed class TeskilatDistrictPageModel
{
    public string Name { get; set; } = string.Empty;

    public string Slug { get; set; } = string.Empty;

    public string Monogram { get; set; } = string.Empty;

    public string? Error { get; set; }

    public bool HasAccount { get; set; }

    public int? SelectedTaskId { get; set; }

    public IReadOnlyList<TeskilatDistrictTaskModel> Tasks { get; set; } = [];

    public IReadOnlyList<TeskilatMessageLineModel> Messages { get; set; } = [];

    public int? OpenArchiveId { get; set; }

    public IReadOnlyList<TeskilatArchiveRowModel> Archives { get; set; } = [];

    public IReadOnlyList<TeskilatMessageLineModel> ArchiveMessages { get; set; } = [];
}

public sealed class TeskilatDistrictFormPageModel
{
    public string Name { get; set; } = string.Empty;

    public string Slug { get; set; } = string.Empty;

    public string Monogram { get; set; } = string.Empty;

    public string? Error { get; set; }

    public string? Title { get; set; }

    public string? Body { get; set; }

    public string? Due { get; set; }
}

public sealed class TeskilatDistrictTaskModel
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string ProgressLabel { get; set; } = string.Empty;

    public TeskilatTaskProgress Progress { get; set; } = TeskilatTaskProgress.Verildi;
}

public sealed class TeskilatArchivePageModel
{
    public IReadOnlyList<TeskilatArchiveRowModel> Rows { get; set; } = [];

    public IReadOnlyList<TeskilatArchiveDistrictModel> Districts { get; set; } = [];
}

public sealed class TeskilatArchiveDistrictModel
{
    public string Name { get; set; } = string.Empty;

    public IReadOnlyList<TeskilatArchiveRowModel> Tasks { get; set; } = [];
}

public sealed class TeskilatArchiveRowModel
{
    public int TaskId { get; set; }

    public string DistrictName { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Started { get; set; } = string.Empty;

    public string Finished { get; set; } = string.Empty;

    public int MessageCount { get; set; }
}

public sealed class TeskilatArchiveThreadPageModel
{
    public int TaskId { get; set; }

    public string DistrictName { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public IReadOnlyList<TeskilatMessageLineModel> Messages { get; set; } = [];
}

public sealed class TeskilatBoardCableModel
{
    public int TaskId { get; set; }

    public string Title { get; set; } = string.Empty;

    public TeskilatTaskProgress Progress { get; set; } = TeskilatTaskProgress.Verildi;
}
