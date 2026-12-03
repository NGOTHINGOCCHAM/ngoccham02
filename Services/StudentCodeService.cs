using Microsoft.EntityFrameworkCore;
using DemoMVC.Data;

namespace DemoMVC.Services;

// Sinh mã sinh viên dạng 2821050199 = 28 (năm nhập học 2028) + 21 (hệ đào tạo) + 05 (ngành) + 0199 (số thứ tự).
// Buổi 15: tách khỏi StudentController để chức năng nhập Excel dùng chung
public class StudentCodeService
{
    private readonly ApplicationDbContext _context;

    public StudentCodeService(ApplicationDbContext context)
    {
        _context = context;
    }

    // 6 số đầu của mã sinh viên: 2 số cuối năm nhập học + mã hệ đào tạo + mã ngành, ví dụ 2028, 21, 05 -> "282105"
    public static string CodePrefix(int enrollmentYear, string trainingSystemCode, string majorCode)
    {
        return $"{enrollmentYear % 100:D2}{trainingSystemCode}{majorCode}";
    }

    // Số thứ tự = số lớn nhất đang có trong cùng năm, hệ, ngành cộng thêm 1,
    // ví dụ đã có 2821050199 thì mã tiếp theo là 2821050200. Trả về null nếu đã hết số (quá 9999).
    public async Task<string?> GenerateAsync(int enrollmentYear, string trainingSystemCode, string majorCode)
    {
        var prefix = CodePrefix(enrollmentYear, trainingSystemCode, majorCode);

        // Các mã cùng 6 số đầu đều dài 10 ký tự nên sắp xếp theo chuỗi cũng là sắp xếp theo số
        var lastCode = await _context.Students
            .Where(s => s.StudentCode.StartsWith(prefix))
            .OrderByDescending(s => s.StudentCode)
            .Select(s => s.StudentCode)
            .FirstOrDefaultAsync();

        var next = lastCode == null ? 1 : int.Parse(lastCode[prefix.Length..]) + 1;
        return next > 9999 ? null : $"{prefix}{next:D4}";
    }
}
