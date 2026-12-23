using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace Document.Repository.ViewModels;

public class RoleAssignmentViewModel
{
    public string? UserId { get; set; }
    public List<string>? SelectedRoles { get; set; }

    /// <summary>Required when CollegeAdmin is selected.</summary>
    public Guid? CollegeId { get; set; }

    [BindNever]
    public string? UserName { get; set; }

    [BindNever]
    public List<string>? AvailableRoles { get; set; }

    [BindNever]
    public SelectList? Colleges { get; set; }
}
