using System.ComponentModel;
using System.Reflection;
using System.Security.Claims;
using DemoMVC.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DemoMVC.Authorization;

// Một quyền = một action của một controller, VD "Student.Save"
public record PermissionItem(string Controller, string Action, string ActionName);
public record PermissionGroup(string Controller, string DisplayName, List<PermissionItem> Actions);

/// <summary>
/// Buổi 14: phân quyền động. Quyền của role lưu trong bảng AspNetRoleClaims
/// với ClaimType = "Permission", ClaimValue = "Controller.Action".
/// Role Admin luôn có toàn quyền.
/// </summary>
public class PermissionService
{
    public const string ClaimType = "Permission";
    public const string AdminRole = IdentitySeeder.AdminRole;

    private static readonly Dictionary<string, string> ActionNames = new()
    {
        ["Index"] = "Xem trang",
        ["List"] = "Xem danh sách / tìm kiếm",
        ["Form"] = "Mở form thêm / sửa",
        ["Save"] = "Thêm / sửa",
        ["Delete"] = "Xoá",
        ["Details"] = "Xem chi tiết",
        ["NextCode"] = "Xem trước mã sinh viên",
        ["Permissions"] = "Xem quyền của role",
        ["SavePermissions"] = "Lưu phân quyền",
        ["Template"] = "Tải file mẫu",
        ["Upload"] = "Upload file và xem trước",
        ["Confirm"] = "Xác nhận ghi dữ liệu",
    };

    private readonly ApplicationDbContext _db;
    private readonly IActionDescriptorCollectionProvider _actions;
    private HashSet<string>? _cache; // quyền của người dùng hiện tại, chỉ tính 1 lần mỗi request

    public PermissionService(ApplicationDbContext db, IActionDescriptorCollectionProvider actions)
    {
        _db = db;
        _actions = actions;
    }

    public static string Key(string controller, string action) => $"{controller}.{action}";

    /// <summary>Danh sách tất cả controller / action cần phân quyền (bỏ qua các action [AllowAnonymous])</summary>
    public List<PermissionGroup> GetAllPermissions()
    {
        return _actions.ActionDescriptors.Items
            .OfType<ControllerActionDescriptor>()
            .Where(a => !IsAnonymous(a))
            .GroupBy(a => a.ControllerName)
            .Select(g => new PermissionGroup(
                g.Key,
                g.First().ControllerTypeInfo.GetCustomAttribute<DisplayNameAttribute>()?.DisplayName ?? g.Key,
                g.Select(a => a.ActionName).Distinct()
                    .Select(a => new PermissionItem(g.Key, a, ActionNames.GetValueOrDefault(a, a)))
                    .ToList()))
            .OrderBy(g => g.DisplayName)
            .ToList();
    }

    public static bool IsAnonymous(ControllerActionDescriptor a)
        => a.EndpointMetadata.OfType<IAllowAnonymous>().Any();

    public async Task<bool> HasPermissionAsync(ClaimsPrincipal user, string controller, string action)
    {
        if (!(user.Identity?.IsAuthenticated ?? false)) return false;
        if (user.IsInRole(AdminRole)) return true;

        if (_cache == null)
        {
            var roles = user.FindAll(ClaimTypes.Role).Select(c => c.Value).ToList();
            _cache = (await (from rc in _db.RoleClaims
                             join r in _db.Roles on rc.RoleId equals r.Id
                             where roles.Contains(r.Name!) && rc.ClaimType == ClaimType
                             select rc.ClaimValue!).ToListAsync())
                     .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        return _cache.Contains(Key(controller, action));
    }
}
