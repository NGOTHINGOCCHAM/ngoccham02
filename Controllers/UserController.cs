using System.ComponentModel;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using DemoMVC.Data;
using DemoMVC.Helpers;
using DemoMVC.Models;
using DemoMVC.ViewModels;

namespace DemoMVC.Controllers;

// Buổi 14: danh sách người dùng và gán role cho người dùng (Modal + Ajax)
[DisplayName("Quản lý người dùng")]
public class UserController : AjaxCrudController
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ApplicationDbContext _context;

    public UserController(UserManager<ApplicationUser> userManager, ApplicationDbContext context)
    {
        _userManager = userManager;
        _context = context;
    }

    public IActionResult Index() => View();

    public async Task<IActionResult> List(string? q, int page = 1, int pageSize = PagedList<object>.DefaultPageSize)
    {
        var users = _context.Users.AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            q = q.Trim();
            users = users.Where(u => u.Email!.Contains(q) || (u.FullName != null && u.FullName.Contains(q)));
        }
        var rows = users.OrderBy(u => u.Email).Select(u => new UserRowViewModel
        {
            Id = u.Id,
            Email = u.Email!,
            FullName = u.FullName,
            EmailConfirmed = u.EmailConfirmed,
            Roles = (from ur in _context.UserRoles
                     join r in _context.Roles on ur.RoleId equals r.Id
                     where ur.UserId == u.Id
                     orderby r.Name
                     select r.Name!).ToList()
        });
        return PartialView("_Table", await PagedList<UserRowViewModel>.CreateAsync(rows, page, pageSize, q));
    }

    // GET: /User/Form/{id} (Ajax): modal gán role
    public async Task<IActionResult> Form(string id)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user == null)
        {
            return NotFound();
        }
        return PartialView("_Form", new AssignRolesViewModel
        {
            Id = user.Id,
            Email = user.Email!,
            FullName = user.FullName,
            SelectedRoles = [.. await _userManager.GetRolesAsync(user)],
            AllRoles = await _context.Roles.OrderBy(r => r.Name).Select(r => r.Name!).ToListAsync()
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(AssignRolesViewModel input)
    {
        var user = await _userManager.FindByIdAsync(input.Id);
        if (user == null)
        {
            return JsonFail("Người dùng không còn tồn tại.");
        }

        var allRoles = await _context.Roles.Select(r => r.Name!).ToListAsync();
        var selected = input.SelectedRoles.Where(allRoles.Contains).ToList();
        var current = await _userManager.GetRolesAsync(user);

        // Không cho tự gỡ role Admin của chính mình, tránh không còn ai quản trị
        if (user.Id == _userManager.GetUserId(User)
            && current.Contains(IdentitySeeder.AdminRole) && !selected.Contains(IdentitySeeder.AdminRole))
        {
            return JsonFail("Không thể tự gỡ role Admin của chính mình.");
        }

        await _userManager.RemoveFromRolesAsync(user, current.Except(selected));
        await _userManager.AddToRolesAsync(user, selected.Except(current));
        // Đổi security stamp để cookie đăng nhập cũ của người dùng được làm mới với role mới
        await _userManager.UpdateSecurityStampAsync(user);

        return JsonOk($"Đã gán role cho {user.Email}: {(selected.Count == 0 ? "(không có role)" : string.Join(", ", selected))}.");
    }
}
