using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace DemoMVC.Authorization;

/// <summary>
/// Buổi 14: filter toàn cục kiểm tra quyền trước khi chạy MỌI action của MỌI controller.
///  - Action có [AllowAnonymous]: bỏ qua
///  - Chưa đăng nhập: chuyển tới trang đăng nhập
///  - Không có quyền "Controller.Action": trả về 403 (Ajax nhận JSON, trang thường chuyển tới AccessDenied)
/// </summary>
public class PermissionFilter : IAsyncAuthorizationFilter
{
    private readonly PermissionService _permissions;

    public PermissionFilter(PermissionService permissions)
    {
        _permissions = permissions;
    }

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (context.ActionDescriptor is not ControllerActionDescriptor action) return;
        if (PermissionService.IsAnonymous(action)) return;

        var user = context.HttpContext.User;
        if (!(user.Identity?.IsAuthenticated ?? false))
        {
            context.Result = new ChallengeResult();
            return;
        }

        if (await _permissions.HasPermissionAsync(user, action.ControllerName, action.ActionName)) return;

        var isAjax = context.HttpContext.Request.Headers.XRequestedWith == "XMLHttpRequest";
        context.Result = isAjax
            ? new JsonResult(new { success = false, message = "Bạn không có quyền thực hiện chức năng này" }) { StatusCode = 403 }
            : new ForbidResult();
    }
}
