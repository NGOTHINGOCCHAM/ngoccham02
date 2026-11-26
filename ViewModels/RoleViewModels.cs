using System.ComponentModel.DataAnnotations;

namespace DemoMVC.ViewModels;

// Buổi 14: dữ liệu của form Thêm / Sửa role và của bảng danh sách role
public class RoleViewModel
{
    public string? Id { get; set; }

    [Display(Name = "Tên role")]
    [Required(ErrorMessage = "Vui lòng nhập tên role")]
    [StringLength(50, ErrorMessage = "Tên role tối đa 50 ký tự")]
    [RegularExpression("^[A-Za-z0-9_]+$", ErrorMessage = "Tên role chỉ gồm chữ không dấu, chữ số và dấu _")]
    public string Name { get; set; } = string.Empty;

    public int UserCount { get; set; }
    public int PermissionCount { get; set; }
}

// Buổi 14: một dòng trong bảng người dùng
public class UserRowViewModel
{
    public string Id { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public bool EmailConfirmed { get; set; }
    public List<string> Roles { get; set; } = [];
}

// Buổi 14: form gán role cho người dùng
public class AssignRolesViewModel
{
    public string Id { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public List<string> SelectedRoles { get; set; } = [];
    public List<string> AllRoles { get; set; } = [];
}
