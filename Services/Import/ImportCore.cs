using System.ComponentModel.DataAnnotations;
using System.Globalization;
using DemoMVC.Data;
using ClosedXML.Excel;

namespace DemoMVC.Services.Import;

// Một cột trong file Excel mẫu
public record ImportColumn(string Header, string Note, bool Required = false, bool IsText = false);

// Một dòng dữ liệu đọc từ file Excel và kết quả kiểm tra
public class ImportRow
{
    public int RowNumber { get; set; }
    public Dictionary<string, string?> Values { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Errors { get; } = new();
    public string Key { get; set; } = "";
    public bool Exists { get; set; }          // đã có trong CSDL (trùng khoá)
    public object? Entity { get; set; }       // bản ghi tạo từ dòng này
    public bool IsValid => Errors.Count == 0;

    public string? Get(string header) => Values.TryGetValue(header, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
}

public enum ImportMode
{
    Append,     // Ghi bổ sung: chỉ thêm dòng mới, bỏ qua dòng trùng khoá
    Overwrite   // Ghi đè: thêm dòng mới và cập nhật dòng trùng khoá
}

public class ImportResult
{
    public int Inserted { get; set; }
    public int Updated { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public List<string> Messages { get; } = new();
}

/// <summary>
/// Buổi 15: định nghĩa nhập Excel cho 1 bảng. Mỗi bảng khai báo:
///  - các cột của file mẫu
///  - cách đọc 1 dòng thành bản ghi (kiểm tra dữ liệu, khoá ngoại)
///  - khoá để nhận biết dòng trùng, và cách ghi đè
/// </summary>
public abstract class ImportTable
{
    public abstract string Name { get; }          // VD "Student"
    public abstract string DisplayName { get; }   // VD "Sinh viên"
    public abstract string KeyDescription { get; }
    public abstract ImportColumn[] Columns { get; }

    // Đọc 1 dòng: gán row.Entity, row.Key, row.Exists hoặc thêm lỗi vào row.Errors
    public abstract Task ParseAsync(ApplicationDbContext db, ImportRow row);

    // Ghi 1 dòng hợp lệ vào CSDL. Trả về true nếu thêm mới, false nếu cập nhật
    public abstract Task<bool> ApplyAsync(ApplicationDbContext db, ImportRow row);

    // ---------- Hàm tiện ích cho các lớp con ----------
    protected static void Validate(object entity, ImportRow row)
    {
        var results = new List<ValidationResult>();
        if (!Validator.TryValidateObject(entity, new ValidationContext(entity), results, true))
            row.Errors.AddRange(results.Select(r => r.ErrorMessage ?? "Dữ liệu không hợp lệ"));
    }

    protected static int? ParseInt(ImportRow row, string header)
    {
        var v = row.Get(header);
        if (v == null) return null;
        if (double.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) && d == Math.Floor(d)) return (int)d;
        row.Errors.Add($"Cột \"{header}\" phải là số nguyên");
        return null;
    }

    protected static decimal? ParseDecimal(ImportRow row, string header)
    {
        var v = row.Get(header);
        if (v == null) return null;
        if (decimal.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out var d)) return d;
        row.Errors.Add($"Cột \"{header}\" phải là số");
        return null;
    }

    protected static DateTime? ParseDate(ImportRow row, string header)
    {
        var v = row.Get(header);
        if (v == null) return null;
        string[] formats = { "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd HH:mm:ss" };
        if (DateTime.TryParseExact(v, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        row.Errors.Add($"Cột \"{header}\" phải là ngày (dd/MM/yyyy)");
        return null;
    }

    // Mã 2 chữ số: Excel hay tự đổi "05" thành số 5, nên thêm lại số 0 phía trước
    protected static string? Code2(ImportRow row, string header)
    {
        var v = row.Get(header);
        return v != null && v.Length == 1 && char.IsDigit(v[0]) ? "0" + v : v;
    }

    protected static string Required(ImportRow row, string header)
    {
        var v = row.Get(header);
        if (v == null) row.Errors.Add($"Cột \"{header}\" không được để trống");
        return v ?? "";
    }
}

/// <summary>Đọc file Excel và tạo file mẫu</summary>
public static class ExcelHelper
{
    public static List<ImportRow> Read(Stream stream, ImportTable table, out List<string> errors)
    {
        errors = new List<string>();
        var rows = new List<ImportRow>();
        using var wb = new XLWorkbook(stream);
        var ws = wb.Worksheets.First();
        var used = ws.RangeUsed();
        if (used == null)
        {
            errors.Add("File Excel không có dữ liệu");
            return rows;
        }

        // Dòng 1 là tiêu đề: tìm vị trí từng cột theo tên
        var headerRow = ws.Row(used.FirstRow().RowNumber());
        var map = new Dictionary<int, string>();
        foreach (var cell in headerRow.CellsUsed())
        {
            var h = cell.GetString().Trim();
            var col = table.Columns.FirstOrDefault(c => string.Equals(c.Header, h, StringComparison.OrdinalIgnoreCase));
            if (col != null) map[cell.Address.ColumnNumber] = col.Header;
        }
        var missing = table.Columns.Where(c => c.Required && !map.ContainsValue(c.Header)).Select(c => c.Header).ToList();
        if (missing.Count > 0)
        {
            errors.Add($"File thiếu cột bắt buộc: {string.Join(", ", missing)}. Hãy tải file mẫu để xem đúng định dạng.");
            return rows;
        }

        for (var r = headerRow.RowNumber() + 1; r <= used.LastRow().RowNumber(); r++)
        {
            var row = new ImportRow { RowNumber = r };
            foreach (var (colNo, header) in map)
                row.Values[header] = CellText(ws.Cell(r, colNo));
            if (row.Values.Values.All(string.IsNullOrWhiteSpace)) continue; // bỏ dòng trống
            rows.Add(row);
        }
        if (rows.Count == 0) errors.Add("File Excel không có dòng dữ liệu nào");
        return rows;
    }

    private static string? CellText(IXLCell cell)
    {
        if (cell.IsEmpty()) return null;
        return cell.DataType switch
        {
            XLDataType.DateTime => cell.GetDateTime().ToString("yyyy-MM-dd"),
            XLDataType.Number => cell.GetDouble().ToString(CultureInfo.InvariantCulture),
            XLDataType.Boolean => cell.GetBoolean().ToString(),
            _ => cell.GetFormattedString()
        };
    }

    // File mẫu: dòng tiêu đề + dòng ghi chú (comment) cho từng cột
    public static byte[] Template(ImportTable table)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(table.DisplayName.Length > 31 ? table.Name : table.DisplayName);
        for (var i = 0; i < table.Columns.Length; i++)
        {
            var c = table.Columns[i];
            var cell = ws.Cell(1, i + 1);
            cell.Value = c.Header;
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = c.Required ? XLColor.LightGreen : XLColor.LightGray;
            cell.CreateComment().AddText((c.Required ? "(Bắt buộc) " : "") + c.Note);
            if (c.IsText) ws.Column(i + 1).Style.NumberFormat.Format = "@"; // giữ số 0 ở đầu
            ws.Column(i + 1).Width = Math.Max(14, c.Header.Length + 4);
        }
        ws.SheetView.FreezeRows(1);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
