using System.ComponentModel;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using DemoMVC.Authorization;
using DemoMVC.Data;
using DemoMVC.Helpers;
using DemoMVC.ViewModels;

namespace DemoMVC.Controllers;

// Buổi 14: CRUD role (Modal + Ajax) và phân quyền động cho từng role
[DisplayName("Quản lý role")]
public class RoleController : AjaxCrudController
{
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly ApplicationDbContext _context;
    private readonly PermissionService _permissions;

    public RoleController(RoleManager<IdentityRole> roleManager, ApplicationDbContext context, PermissionService permissions)
    {
        _roleManager = roleManager;
        _context = context;
        _permissions = permissions;
    }

    public IActionResult Index() => View();

    public async Task<IActionResult> List(string? q, int page = 1, int pageSize = PagedList<object>.DefaultPageSize)
    {
        var roles = _context.Roles.AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            q = q.Trim();
            roles = roles.Where(r => r.Name!.Contains(q));
        }
        var rows = roles.OrderBy(r => r.Name).Select(r => new RoleViewModel
        {
            Id = r.Id,
            Name = r.Name!,
            UserCount = _context.UserRoles.Count(ur => ur.RoleId == r.Id),
            PermissionCount = _context.RoleClaims.Count(rc => rc.RoleId == r.Id && rc.ClaimType == PermissionService.ClaimType)
        });
        return PartialView("_Table", await PagedList<RoleViewModel>.CreateAsync(rows, page, pageSize, q));
    }

    public async Task<IActionResult> Form(string? id)
    {
        if (id == null)
        {
            return PartialView("_Form", new RoleViewModel());
        }
        var role = await _roleManager.FindByIdAsync(id);
        if (role == null)
        {
            return NotFound();
        }
        return PartialView("_Form", new RoleViewModel { Id = role.Id, Name = role.Name! });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(RoleViewModel input)
    {
        if (ModelState.IsValid
            && await _context.Roles.AnyAsync(r => r.NormalizedName == input.Name.ToUpper() && r.Id != input.Id))
        {
            ModelState.AddModelError(nameof(RoleViewModel.Name), "Tên role đã tồn tại");
        }
        if (!ModelState.IsValid)
        {
            return FormWithErrors(input);
        }

        IdentityResult result;
        if (string.IsNullOrEmpty(input.Id))
        {
            result = await _roleManager.CreateAsync(new IdentityRole(input.Name));
        }
        else
        {
            var role = await _roleManager.FindByIdAsync(input.Id);
            if (role == null)
            {
                return JsonFail("Role không còn tồn tại.");
            }
            if (role.Name == PermissionService.AdminRole && input.Name != role.Name)
            {
                return JsonFail("Không được đổi tên role Admin.");
            }
            role.Name = input.Name;
            result = await _roleManager.UpdateAsync(role);
        }

        if (!result.Succeeded)
        {
            return JsonFail(string.Join(" ", result.Errors.Select(e => e.Description)));
        }
        return JsonOk(string.IsNullOrEmpty(input.Id) ? $"Đã thêm role \"{input.Name}\"." : $"Đã cập nhật role \"{input.Name}\".");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(string id)
    {
        var role = await _roleManager.FindByIdAsync(id);
        if (role == null)
        {
            return JsonFail("Role không còn tồn tại.");
        }
        if (role.Name == PermissionService.AdminRole)
        {
            return JsonFail("Không được xoá role Admin.");
        }
        if (await _context.UserRoles.AnyAsync(ur => ur.RoleId == id))
        {
            return JsonFail($"Không xoá được role \"{role.Name}\" vì đang được gán cho người dùng.");
        }
        await _roleManager.DeleteAsync(role); // các quyền của role (AspNetRoleClaims) bị xoá theo
        return JsonOk($"Đã xoá role \"{role.Name}\".");
    }

    // GET: /Role/Permissions/{id} (Ajax): modal tích chọn các action của tất cả controller
    public async Task<IActionResult> Permissions(string id)
    {
        var role = await _roleManager.FindByIdAsync(id);
        if (role == null)
        {
            return NotFound();
        }
        ViewBag.Role = role;
        ViewBag.Granted = (await _roleManager.GetClaimsAsync(role))
            .Where(c => c.Type == PermissionService.ClaimType)
            .Select(c => c.Value)
            .ToHashSet();
        return PartialView("_Permissions", _permissions.GetAllPermissions());
    }

    // POST: /Role/SavePermissions/{id} (Ajax): lưu các quyền đã tích chọn vào AspNetRoleClaims
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SavePermissions(string id, List<string> permissions)
    {
        var role = await _roleManager.FindByIdAsync(id);
        if (role == null)
        {
            return JsonFail("Role không còn tồn tại.");
        }
        if (role.Name == PermissionService.AdminRole)
        {
            return JsonFail("Role Admin luôn có toàn quyền.");
        }

        // Chỉ nhận những quyền có thật, tránh người dùng tự gửi giá trị lạ
        var valid = _permissions.GetAllPermissions()
            .SelectMany(g => g.Actions)
            .Select(a => PermissionService.Key(a.Controller, a.Action))
            .ToHashSet();
        var selected = permissions.Where(valid.Contains).ToHashSet();

        var current = (await _roleManager.GetClaimsAsync(role)).Where(c => c.Type == PermissionService.ClaimType).ToList();
        foreach (var claim in current.Where(c => !selected.Contains(c.Value)))
        {
            await _roleManager.RemoveClaimAsync(role, claim);
        }
        foreach (var permission in selected.Where(p => current.All(c => c.Value != p)))
        {
            await _roleManager.AddClaimAsync(role, new Claim(PermissionService.ClaimType, permission));
        }
        return JsonOk($"Đã lưu {selected.Count} quyền cho role \"{role.Name}\".");
    }
}
