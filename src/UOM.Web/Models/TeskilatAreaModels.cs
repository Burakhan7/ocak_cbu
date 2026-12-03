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
}
