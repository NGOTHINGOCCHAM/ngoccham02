using Microsoft.EntityFrameworkCore;
using DemoMVC.Data;
using DemoMVC.Models;

namespace DemoMVC.Services.Import;

// Buổi 15: khai báo nhập Excel cho từng bảng dữ liệu (không gồm các bảng của Identity).
// Mỗi bảng: các cột của file mẫu, cách đọc 1 dòng thành bản ghi, khoá để nhận biết dòng đã có và cách ghi đè

public class ProductImport : ImportTable
{
    public override string Name => "Product";
    public override string DisplayName => "Sản phẩm";
    public override string KeyDescription => "Tên sản phẩm";
    public override ImportColumn[] Columns =>
    [
        new("TenSanPham", "Tên sản phẩm", true),
        new("Gia", "Giá (số, ví dụ 1250000)", true)
    ];

    public override async Task ParseAsync(ApplicationDbContext db, ImportRow row)
    {
        var product = new Product { Name = Required(row, "TenSanPham"), Price = ParseDecimal(row, "Gia") ?? 0 };
        if (row.Get("Gia") == null)
        {
            row.Errors.Add("Cột \"Gia\" không được để trống");
        }
        Validate(product, row);
        row.Entity = product;
        row.Key = product.Name.ToUpperInvariant();
        row.Exists = await db.Products.AnyAsync(p => p.Name == product.Name);
    }

    public override async Task<bool> ApplyAsync(ApplicationDbContext db, ImportRow row)
    {
        var product = (Product)row.Entity!;
        var existing = await db.Products.FirstOrDefaultAsync(p => p.Name == product.Name);
        if (existing == null)
        {
            product.CreatedAt = DateTime.UtcNow.AddHours(7); // giờ Việt Nam
            db.Products.Add(product);
            return true;
        }
        existing.Price = product.Price;
        return false;
    }
}

public class FacultyImport : ImportTable
{
    public override string Name => "Faculty";
    public override string DisplayName => "Khoa";
    public override string KeyDescription => "Mã khoa";
    public override ImportColumn[] Columns =>
    [
        new("MaKhoa", "Chữ in hoa không dấu và chữ số, ví dụ CNTT", true, true),
        new("TenKhoa", "Tên khoa, ví dụ Khoa Công nghệ thông tin", true)
    ];

    public override async Task ParseAsync(ApplicationDbContext db, ImportRow row)
    {
        var faculty = new Faculty { FacultyCode = Required(row, "MaKhoa").ToUpperInvariant(), Name = Required(row, "TenKhoa") };
        Validate(faculty, row);
        row.Entity = faculty;
        row.Key = faculty.FacultyCode;
        row.Exists = await db.Faculties.AnyAsync(f => f.FacultyCode == faculty.FacultyCode);
    }

    public override async Task<bool> ApplyAsync(ApplicationDbContext db, ImportRow row)
    {
        var faculty = (Faculty)row.Entity!;
        var existing = await db.Faculties.FindAsync(faculty.FacultyCode);
        if (existing == null)
        {
            db.Faculties.Add(faculty);
            return true;
        }
        existing.Name = faculty.Name;
        return false;
    }
}

public class TrainingSystemImport : ImportTable
{
    public override string Name => "TrainingSystem";
    public override string DisplayName => "Hệ đào tạo";
    public override string KeyDescription => "Mã hệ";
    public override ImportColumn[] Columns =>
    [
        new("MaHe", "Mã hệ 2 chữ số, ví dụ 21", true, true),
        new("TenHe", "Tên hệ đào tạo, ví dụ Đại học chính quy", true)
    ];

    public override async Task ParseAsync(ApplicationDbContext db, ImportRow row)
    {
        var item = new TrainingSystem { TrainingSystemCode = Code2(row, "MaHe") ?? Required(row, "MaHe"), Name = Required(row, "TenHe") };
        Validate(item, row);
        row.Entity = item;
        row.Key = item.TrainingSystemCode;
        row.Exists = await db.TrainingSystems.AnyAsync(t => t.TrainingSystemCode == item.TrainingSystemCode);
    }

    public override async Task<bool> ApplyAsync(ApplicationDbContext db, ImportRow row)
    {
        var item = (TrainingSystem)row.Entity!;
        var existing = await db.TrainingSystems.FindAsync(item.TrainingSystemCode);
        if (existing == null)
        {
            db.TrainingSystems.Add(item);
            return true;
        }
        existing.Name = item.Name;
        return false;
    }
}

public class MajorImport : ImportTable
{
    public override string Name => "Major";
    public override string DisplayName => "Ngành";
    public override string KeyDescription => "Mã ngành";
    public override ImportColumn[] Columns =>
    [
        new("MaNganh", "Mã ngành 2 chữ số, ví dụ 05", true, true),
        new("TenNganh", "Tên ngành, ví dụ Công nghệ thông tin", true),
        new("MaKhoa", "Mã khoa đã có, ví dụ CNTT", true, true)
    ];

    public override async Task ParseAsync(ApplicationDbContext db, ImportRow row)
    {
        var major = new Major
        {
            MajorCode = Code2(row, "MaNganh") ?? Required(row, "MaNganh"),
            Name = Required(row, "TenNganh"),
            FacultyCode = Required(row, "MaKhoa").ToUpperInvariant()
        };
        if (major.FacultyCode != "" && !await db.Faculties.AnyAsync(f => f.FacultyCode == major.FacultyCode))
        {
            row.Errors.Add($"Không có khoa mã \"{major.FacultyCode}\"");
        }
        Validate(major, row);
        row.Entity = major;
        row.Key = major.MajorCode;
        row.Exists = await db.Majors.AnyAsync(m => m.MajorCode == major.MajorCode);
    }

    public override async Task<bool> ApplyAsync(ApplicationDbContext db, ImportRow row)
    {
        var major = (Major)row.Entity!;
        var existing = await db.Majors.FindAsync(major.MajorCode);
        if (existing == null)
        {
            db.Majors.Add(major);
            return true;
        }
        if (existing.FacultyCode != major.FacultyCode)
        {
            // Ngành chuyển khoa thì sinh viên của ngành cũng chuyển theo
            await db.Students.Where(s => s.MajorCode == major.MajorCode)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.FacultyCode, major.FacultyCode));
        }
        existing.Name = major.Name;
        existing.FacultyCode = major.FacultyCode;
        return false;
    }
}

public class StudentImport : ImportTable
{
    private readonly StudentCodeService _codes;

    public StudentImport(StudentCodeService codes)
    {
        _codes = codes;
    }

    public override string Name => "Student";
    public override string DisplayName => "Sinh viên";
    public override string KeyDescription => "Mã sinh viên (để trống thì luôn thêm mới và tự sinh mã)";
    public override ImportColumn[] Columns =>
    [
        new("MaSinhVien", "Để trống để tự sinh mã. Nếu nhập: 10 chữ số, khớp năm nhập học + hệ + ngành", false, true),
        new("HoTen", "Họ và tên", true),
        new("NgaySinh", "Ngày sinh (dd/MM/yyyy)"),
        new("Email", "Email"),
        new("NamNhapHoc", "Năm nhập học, ví dụ 2028", true),
        new("MaHe", "Mã hệ đào tạo đã có, ví dụ 21", true, true),
        new("MaNganh", "Mã ngành đã có, ví dụ 05", true, true)
    ];

    public override async Task ParseAsync(ApplicationDbContext db, ImportRow row)
    {
        var student = new Student
        {
            StudentCode = row.Get("MaSinhVien") ?? "",
            FullName = Required(row, "HoTen"),
            DateOfBirth = ParseDate(row, "NgaySinh"),
            Email = row.Get("Email"),
            EnrollmentYear = ParseInt(row, "NamNhapHoc") ?? 0,
            TrainingSystemCode = Code2(row, "MaHe") ?? Required(row, "MaHe"),
            MajorCode = Code2(row, "MaNganh") ?? Required(row, "MaNganh")
        };
        if (row.Get("NamNhapHoc") == null)
        {
            row.Errors.Add("Cột \"NamNhapHoc\" không được để trống");
        }

        var major = student.MajorCode == "" ? null : await db.Majors.FindAsync(student.MajorCode);
        if (student.MajorCode != "" && major == null)
        {
            row.Errors.Add($"Không có ngành mã \"{student.MajorCode}\"");
        }
        if (student.TrainingSystemCode != "" && !await db.TrainingSystems.AnyAsync(t => t.TrainingSystemCode == student.TrainingSystemCode))
        {
            row.Errors.Add($"Không có hệ đào tạo mã \"{student.TrainingSystemCode}\"");
        }
        student.FacultyCode = major?.FacultyCode ?? "";

        // Mã nhập tay phải đúng cấu trúc: 6 số đầu khớp năm, hệ, ngành
        if (student.StudentCode != "")
        {
            var prefix = StudentCodeService.CodePrefix(student.EnrollmentYear, student.TrainingSystemCode, student.MajorCode);
            if (student.StudentCode.Length != 10 || !student.StudentCode.All(char.IsDigit) || !student.StudentCode.StartsWith(prefix))
            {
                row.Errors.Add($"Mã sinh viên \"{student.StudentCode}\" không hợp lệ, phải có dạng {prefix}XXXX");
            }
        }
        Validate(student, row);

        row.Entity = student;
        row.Key = student.StudentCode; // trống: luôn là dòng mới
        row.Exists = student.StudentCode != "" && await db.Students.AnyAsync(s => s.StudentCode == student.StudentCode);
    }

    public override async Task<bool> ApplyAsync(ApplicationDbContext db, ImportRow row)
    {
        var student = (Student)row.Entity!;
        var existing = student.StudentCode == "" ? null
            : await db.Students.FirstOrDefaultAsync(s => s.StudentCode == student.StudentCode);
        if (existing == null)
        {
            if (student.StudentCode == "")
            {
                student.StudentCode = await _codes.GenerateAsync(student.EnrollmentYear, student.TrainingSystemCode, student.MajorCode)
                    ?? throw new InvalidOperationException("Đã dùng hết số thứ tự (9999) cho năm, hệ và ngành này.");
            }
            db.Students.Add(student);
            await db.SaveChangesAsync(); // lưu ngay để sinh viên kế tiếp nhận số thứ tự tiếp theo
            return true;
        }
        // Ghi đè: mã sinh viên giữ nguyên nên năm nhập học, hệ, ngành không đổi
        existing.FullName = student.FullName;
        existing.DateOfBirth = student.DateOfBirth;
        existing.Email = student.Email;
        return false;
    }
}
