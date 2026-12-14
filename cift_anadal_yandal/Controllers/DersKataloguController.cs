using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using cift_anadal_yandal.Models;
using cift_anadal_yandal.Services;

namespace cift_anadal_yandal.Controllers;

[Authorize(Roles = "Koordinator,BolumBaskani")]
public class DersKataloguController : Controller
{
    private readonly CiftAnadalYandalDbContext _context;
    private readonly IslemKaydiServisi _audit;

    public DersKataloguController(CiftAnadalYandalDbContext context, IslemKaydiServisi audit)
    {
        _context = context;
        _audit = audit;
    }

    public async Task<IActionResult> Index()
    {
        var dersler = await _context.Derslers
            .OrderBy(d => d.Yariyil)
            .ThenBy(d => d.DersKodu)
            .ToListAsync();

        return View(dersler);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Koordinator")]
    public async Task<IActionResult> DersEkle(string? dersKodu, string? dersAdi, int akts, int? yariyil, bool secmeliMi, string? aciklama, string? gerekce)
    {
        if (string.IsNullOrWhiteSpace(dersAdi) || string.IsNullOrWhiteSpace(gerekce))
        {
            TempData["Hata"] = "Ders adı ve gerekçe zorunludur.";
            return RedirectToAction(nameof(Index));
        }

        if (akts < 1 || akts > 30)
        {
            TempData["Hata"] = "AKTS değeri 1 ile 30 arasında olmalıdır.";
            return RedirectToAction(nameof(Index));
        }

        if (yariyil.HasValue && (yariyil.Value < 1 || yariyil.Value > 12))
        {
            TempData["Hata"] = "Yarıyıl bilgisi 1 ile 12 arasında olmalıdır.";
            return RedirectToAction(nameof(Index));
        }

        string? temizKod = string.IsNullOrWhiteSpace(dersKodu) ? null : dersKodu.Trim();
        if (temizKod != null)
        {
            bool kodVarMi = await _context.Derslers.AnyAsync(d => d.DersKodu == temizKod);
            if (kodVarMi)
            {
                TempData["Hata"] = $"'{temizKod}' ders kodu katalogda zaten kayıtlı.";
                return RedirectToAction(nameof(Index));
            }
        }

        var yeniDers = new Dersler
        {
            DersKodu = temizKod,
            DersAdi = dersAdi.Trim(),
            Akts = akts,
            Yariyil = yariyil,
            SecmeliMi = secmeliMi,
            AktifMi = true,
            Aciklama = string.IsNullOrWhiteSpace(aciklama) ? null : aciklama.Trim()
        };

        _context.Derslers.Add(yeniDers);
        await _context.SaveChangesAsync();

        var yeniOzet = new { yeniDers.DersKodu, yeniDers.DersAdi, yeniDers.Akts, yeniDers.Yariyil, yeniDers.SecmeliMi, yeniDers.AktifMi, yeniDers.Aciklama };
        await _audit.KaydetAsync("Dersler", yeniDers.DersId, "Ekleme", null, yeniOzet, gerekce.Trim());

        TempData["Basari"] = "Ders kataloğa eklendi.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Koordinator")]
    public async Task<IActionResult> DersGuncelle(int dersId, string? dersKodu, string? dersAdi, int akts, int? yariyil, bool secmeliMi, bool aktifMi, string? aciklama, string? gerekce)
    {
        if (string.IsNullOrWhiteSpace(dersAdi) || string.IsNullOrWhiteSpace(gerekce))
        {
            TempData["Hata"] = "Ders adı ve değişiklik gerekçesi zorunludur.";
            return RedirectToAction(nameof(Index));
        }

        if (akts < 1 || akts > 30)
        {
            TempData["Hata"] = "AKTS değeri 1 ile 30 arasında olmalıdır.";
            return RedirectToAction(nameof(Index));
        }

        if (yariyil.HasValue && (yariyil.Value < 1 || yariyil.Value > 12))
        {
            TempData["Hata"] = "Yarıyıl bilgisi 1 ile 12 arasında olmalıdır.";
            return RedirectToAction(nameof(Index));
        }

        var ders = await _context.Derslers.FindAsync(dersId);
        if (ders == null) return NotFound();

        string? temizKod = string.IsNullOrWhiteSpace(dersKodu) ? null : dersKodu.Trim();
        if (temizKod != null)
        {
            bool kodBaskasindaVar = await _context.Derslers.AnyAsync(d => d.DersKodu == temizKod && d.DersId != dersId);
            if (kodBaskasindaVar)
            {
                TempData["Hata"] = $"'{temizKod}' ders kodu başka bir derste zaten kayıtlı.";
                return RedirectToAction(nameof(Index));
            }
        }

        var eski = new { ders.DersKodu, ders.DersAdi, ders.Akts, ders.Yariyil, ders.SecmeliMi, ders.AktifMi, ders.Aciklama };

        ders.DersKodu = temizKod;
        ders.DersAdi = dersAdi.Trim();
        ders.Akts = akts;
        ders.Yariyil = yariyil;
        ders.SecmeliMi = secmeliMi;
        ders.AktifMi = aktifMi; // Silmek yerine pasifleştirme
        ders.Aciklama = string.IsNullOrWhiteSpace(aciklama) ? null : aciklama.Trim();

        await _context.SaveChangesAsync();

        var yeni = new { ders.DersKodu, ders.DersAdi, ders.Akts, ders.Yariyil, ders.SecmeliMi, ders.AktifMi, ders.Aciklama };
        await _audit.KaydetAsync("Dersler", ders.DersId, "Guncelleme", eski, yeni, gerekce.Trim());

        TempData["Basari"] = "Ders katalog kaydı güncellendi.";
        return RedirectToAction(nameof(Index));
    }
}