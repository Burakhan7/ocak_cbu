using System.ComponentModel.DataAnnotations;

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
}

public sealed class TeskilatAccountsPageModel
{
    public IReadOnlyList<TeskilatAccountRowModel> Accounts { get; set; } = [];

    public int? ErrorAccountId { get; set; }

    public string? Error { get; set; }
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

    public IReadOnlyList<TeskilatPermissionRowModel> Pairs { get; set; } = [];
}

public sealed class TeskilatPermissionRowModel
{
    public int Id { get; set; }

    public string FromName { get; set; } = string.Empty;

    public string ToName { get; set; } = string.Empty;

    public bool IsOpen { get; set; }
}
