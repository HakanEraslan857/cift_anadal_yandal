using System;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using cift_anadal_yandal.Models;
using System.Text.Encodings.Web;
using System.Text.Unicode;

namespace cift_anadal_yandal.Services;

public class IslemKaydiServisi
{
    private readonly CiftAnadalYandalDbContext _context;
    private readonly IHttpContextAccessor _httpContextAccessor;

    private static readonly JsonSerializerOptions JsonAyarlari = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    public IslemKaydiServisi(CiftAnadalYandalDbContext context, IHttpContextAccessor httpContextAccessor)
    {
        _context = context;
        _httpContextAccessor = httpContextAccessor;
    }

    public async Task KaydetAsync(
        string tabloAdi,
        object kayitId,
        string islemTuru,
        object? eskiDeger,
        object? yeniDeger,
        string? gerekce = null)
    {
        var httpContext = _httpContextAccessor.HttpContext;
        var kullaniciAdi = httpContext?.User?.Identity?.Name ?? "Sistem";
        var rol = httpContext?.User?.FindFirst(ClaimTypes.Role)?.Value ?? "Sistem";
        var ip = httpContext?.Connection?.RemoteIpAddress?.ToString();

        var log = new IslemKayitlari
        {
            IslemTarihi = DateTime.Now,
            KullaniciAdi = kullaniciAdi,
            KullaniciRolu = rol,
            TabloAdi = tabloAdi,
            KayitId = kayitId.ToString() ?? "-",
            IslemTuru = islemTuru,
            EskiDeger = eskiDeger != null ? JsonSerializer.Serialize(eskiDeger, JsonAyarlari) : null,
            YeniDeger = yeniDeger != null ? JsonSerializer.Serialize(yeniDeger, JsonAyarlari) : null,
            Gerekce = gerekce,
            IpAdresi = ip
        };

        _context.IslemKayitlaris.Add(log);
        await _context.SaveChangesAsync();
    }
}