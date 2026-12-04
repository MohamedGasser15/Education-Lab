namespace EduLab_MVC.Models.DTOs.Auth;

public class ExternalLoginPopupResultViewModel
{
    public string Status { get; set; } = "error"; // "success", "cancelled", "error"
    public string RedirectUrl { get; set; } = "/Learner/Home/Index";
    public string Message { get; set; } = string.Empty;
    public string AttemptId { get; set; } = string.Empty;
    public string TargetOrigin { get; set; } = string.Empty;
}
