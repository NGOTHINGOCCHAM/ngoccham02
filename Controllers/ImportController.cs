using System.ComponentModel;
using DemoMVC.Data;
using DemoMVC.Services.Import;
using DemoMVC.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace DemoMVC.Controllers;

/// <summary>
/// Buổi 15: nhập dữ liệu từ file Excel vào các bảng (trừ các bảng của Identity).
///  1. Chọn bảng, tải file mẫu, upload file .xlsx
///  2. Xem trước: dòng mới / dòng trùng khoá (đã có trong CSDL) / dòng lỗi
///  3. Xác nhận: Ghi bổ sung (chỉ thêm dòng mới) hoặc Ghi đè (thêm mới + cập nhật dòng trùng)
/// </summary>
[DisplayName("Nhập dữ liệu từ Excel")]
public class ImportController : Controller
{
    private const long MaxFileSize = 5 * 1024 * 1024; // 5 MB
    private readonly ApplicationDbContext _db;
    private readonly IEnumerable<ImportTable> _tables;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<ImportController> _logger;

    public ImportController(ApplicationDbContext db, IEnumerable<ImportTable> tables, IWebHostEnvironment env, ILogger<ImportController> logger)
    {
        _db = db;
        _tables = tables;
        _env = env;
        _logger = logger;
    }

    private ImportTable? Find(string? name) => _tables.FirstOrDefault(t => t.Name == name);

    // File upload được lưu tạm ở đây giữa bước xem trước và bước xác nhận
    private string TempPath(string token) => Path.Combine(_env.ContentRootPath, "App_Data", "Imports", token + ".xlsx");

    public IActionResult Index(string? table)
    {
        ViewBag.Tables = new SelectList(_tables, nameof(ImportTable.Name), nameof(ImportTable.DisplayName), table);
        return View(Find(table));
    }

    // Tải file Excel mẫu của bảng
    public IActionResult Template(string table)
    {
        var t = Find(table);
        if (t == null) return NotFound();
        return File(ExcelHelper.Template(t),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"Mau_{t.Name}.xlsx");
    }

    // Bước 1 -> 2: upload file và xem trước
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxFileSize + 100_000)]
    public async Task<IActionResult> Upload(string table, IFormFile? file)
    {
        var t = Find(table);
        if (t == null) return NotFound();

        if (file == null || file.Length == 0)
            return Error(t, "Vui lòng chọn file Excel (.xlsx)");
        if (!Path.GetExtension(file.FileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
            return Error(t, "Chỉ hỗ trợ file Excel định dạng .xlsx");
        if (file.Length > MaxFileSize)
            return Error(t, "File quá lớn (tối đa 5 MB)");

        var token = Guid.NewGuid().ToString("N");
        var path = TempPath(token);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using (var fs = System.IO.File.Create(path))
            await file.CopyToAsync(fs);

        var (rows, errors) = await ParseFileAsync(t, path);
        if (errors.Count > 0)
        {
            System.IO.File.Delete(path);
            return Error(t, string.Join(" ", errors));
        }

        return View("Preview", new ImportPreviewViewModel { Table = t, Token = token, FileName = file.FileName, Rows = rows });
    }

    // Bước 3: xác nhận ghi dữ liệu
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm(string table, string token, ImportMode mode)
    {
        var t = Find(table);
        if (t == null) return NotFound();
        if (!Guid.TryParseExact(token, "N", out _) || !System.IO.File.Exists(TempPath(token)))
            return Error(t, "Phiên nhập dữ liệu đã hết hạn, vui lòng upload lại file");

        var path = TempPath(token);
        var (rows, errors) = await ParseFileAsync(t, path); // đọc lại vì dữ liệu có thể đã thay đổi
        var result = new ImportResult { Failed = rows.Count(r => !r.IsValid) };

        if (errors.Count == 0)
        {
            await using var tx = await _db.Database.BeginTransactionAsync();
            try
            {
                foreach (var row in rows.Where(r => r.IsValid))
                {
                    if (row.Exists && mode == ImportMode.Append)
                    {
                        result.Skipped++;
                        continue;
                    }
                    if (await t.ApplyAsync(_db, row)) result.Inserted++;
                    else result.Updated++;
                }
                await _db.SaveChangesAsync();
                await tx.CommitAsync();
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                _logger.LogError(ex, "Lỗi nhập Excel bảng {Table}", t.Name);
                System.IO.File.Delete(path);
                return Error(t, "Có lỗi khi ghi dữ liệu, không có dòng nào được lưu: " + (ex.InnerException?.Message ?? ex.Message));
            }
        }
        System.IO.File.Delete(path);

        TempData["Message"] = $"Nhập {t.DisplayName} ({(mode == ImportMode.Overwrite ? "ghi đè" : "ghi bổ sung")}): "
            + $"thêm mới {result.Inserted}, cập nhật {result.Updated}, bỏ qua {result.Skipped} dòng trùng, {result.Failed} dòng lỗi.";
        return RedirectToAction(nameof(Index), new { table = t.Name });
    }

    // Đọc file + kiểm tra từng dòng + đánh dấu các dòng trùng khoá ngay trong file
    private async Task<(List<ImportRow> rows, List<string> errors)> ParseFileAsync(ImportTable t, string path)
    {
        List<ImportRow> rows;
        List<string> errors;
        try
        {
            await using var fs = System.IO.File.OpenRead(path);
            rows = ExcelHelper.Read(fs, t, out errors);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không đọc được file Excel");
            return (new(), new() { "Không đọc được file, hãy kiểm tra lại file Excel (.xlsx)" });
        }

        var seen = new Dictionary<string, int>();
        foreach (var row in rows)
        {
            await t.ParseAsync(_db, row);
            if (row.Key == "") continue;
            if (seen.TryGetValue(row.Key, out var first))
                row.Errors.Add($"Trùng khoá với dòng {first} trong file");
            else
                seen[row.Key] = row.RowNumber;
        }
        return (rows, errors);
    }

    private IActionResult Error(ImportTable t, string message)
    {
        TempData["Error"] = message;
        return RedirectToAction(nameof(Index), new { table = t.Name });
    }
}
