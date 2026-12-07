using System.ComponentModel.DataAnnotations;
using RepairTracker.Domain;

namespace RepairTracker.Web.Models;

public class ReportIssueInput
{
    // Which property it's for. Comes from the form, so the server checks the user really lives there.
    public Guid PropertyId { get; set; }

    [Required(ErrorMessage = "Give the problem a short title.")]
    [StringLength(120)]
    [Display(Name = "What's the problem?")]
    public string Title { get; set; } = "";

    [Required(ErrorMessage = "Describe the problem.")]
    [StringLength(4000)]
    [Display(Name = "Details")]
    public string Description { get; set; } = "";

    // EnumDataType rejects made-up values like Priority=99 with a validation error instead of a crash
    [EnumDataType(typeof(IssuePriority))]
    [Display(Name = "How urgent is it?")]
    public IssuePriority Priority { get; set; } = IssuePriority.Normal;
}