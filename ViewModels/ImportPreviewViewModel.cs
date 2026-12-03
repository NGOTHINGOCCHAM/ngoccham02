using DemoMVC.Services.Import;

namespace DemoMVC.ViewModels;

// Buổi 15: kết quả đọc file Excel, hiển thị để người dùng xác nhận ghi đè / ghi bổ sung
public class ImportPreviewViewModel
{
    public ImportTable Table { get; set; } = null!;
    public string Token { get; set; } = "";
    public string FileName { get; set; } = "";
    public List<ImportRow> Rows { get; set; } = new();

    public int NewCount => Rows.Count(r => r.IsValid && !r.Exists);
    public int ExistCount => Rows.Count(r => r.IsValid && r.Exists);
    public int ErrorCount => Rows.Count(r => !r.IsValid);
}
