using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using cift_anadal_yandal.Models;
using cift_anadal_yandal.Services;

namespace cift_anadal_yandal.Controllers;

[Authorize(Roles = "Koordinator,BolumBaskani")]
public class KararlarController : Controller
{
    private static readonly string[] KesinlesmisDurumlar =
    {
        "Mezun",
        "Sertifika Aldı",
        "Kaydı Silindi"
    };

    private readonly CiftAnadalYandalDbContext _context;
    private readonly KararUyariServisi _uyariServisi;
    private readonly IslemKaydiServisi _audit;

    public KararlarController(
        CiftAnadalYandalDbContext context,
        KararUyariServisi uyariServisi,
        IslemKaydiServisi audit)
    {
        _context = context;
        _uyariServisi = uyariServisi;
        _audit = audit;
    }

    // GET: Kararlar (Sistem uyarıları + Koordinatör karar ve resmi form paneli)
    public async Task<IActionResult> Index()
    {
        var raporlar = await _uyariServisi.TumOgrencilerIcinUyarilariHesaplaAsync();
        return View(raporlar);
    }

    // POST: Kararlar/KararVer (Sistem uyarır, kararı koordinatör gerekçesiyle verir)
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Koordinator")]
    public async Task<IActionResult> KararVer(
        int ogrenciId,
        string kararTuru,
        string? kararNo,
        string? dayanakYonergeMaddesi,
        string? gerekce)
    {
        var izinliKararlar = new[]
        {
            "Mezuniyet Onayı",
            "Yan Dal Sertifikası",
            "Kayıt Silme",
            "İlişik Kesme - Yan Dal Geçiş Hakkı",
            "Uyarı / Takipte"
        };

        if (!izinliKararlar.Contains(kararTuru)) return BadRequest();

        if (string.IsNullOrWhiteSpace(gerekce))
        {
            TempData["Hata"] = "Karar kaydı için gerekçe girmek zorunludur.";
            return RedirectToAction(nameof(Index));
        }

        var ogrenci = await _context.Ogrencilers.FindAsync(ogrenciId);
        if (ogrenci == null) return NotFound();

        if (!ogrenci.AktifMi)
        {
            TempData["Hata"] = "Pasif durumdaki öğrenci için yeni program kararı verilemez.";
            return RedirectToAction(nameof(Index));
        }

        if (KesinlesmisDurumlar.Contains(ogrenci.ProgramDurumu ?? "") && kararTuru != "Uyarı / Takipte")
        {
            TempData["Hata"] = $"{ogrenci.OgrenciNo} numaralı öğrencinin durumu '{ogrenci.ProgramDurumu}' olarak kesinleşmiştir.";
            return RedirectToAction(nameof(Index));
        }

        string programTuru = ogrenci.BasvuruTuru ?? "Çift Anadal";
        if (kararTuru == "Yan Dal Sertifikası" && programTuru != "Yandal")
        {
            TempData["Hata"] = "'Yan Dal Sertifikası' kararı yalnızca Yan Dal öğrencileri için verilebilir.";
            return RedirectToAction(nameof(Index));
        }

        if (kararTuru == "İlişik Kesme - Yan Dal Geçiş Hakkı" && programTuru != "Çift Anadal")
        {
            TempData["Hata"] = "'İlişik Kesme - Yan Dal Geçiş Hakkı' kararı yalnızca Çift Anadal öğrencileri için verilebilir.";
            return RedirectToAction(nameof(Index));
        }

        var raporlar = await _uyariServisi.TumOgrencilerIcinUyarilariHesaplaAsync();
        var ozet = raporlar.FirstOrDefault(r => r.Ogrenci.OgrenciId == ogrenciId);

        var eskiDurum = new
        {
            ogrenci.ProgramDurumu,
            ogrenci.BasvuruAcikMi,
            ogrenci.AyniYandaldanKaydiSilindiMi
        };

        string uyariOzeti = ozet != null && ozet.Uyarilar.Any()
            ? string.Join(" | ", ozet.Uyarilar.Select(u => $"{u.Baslik}: {u.Mesaj}"))
            : "Sistem uyarısı yok (Koordinatör inisiyatifi)";

        var karar = new ProgramKararlari
        {
            OgrenciId = ogrenci.OgrenciId,
            ProgramTuru = programTuru,
            KararTuru = kararTuru,
            KararNo = string.IsNullOrWhiteSpace(kararNo) ? null : kararNo.Trim(),
            KararTarihi = DateTime.UtcNow.AddHours(3),
            Gerekce = gerekce.Trim(),
            DayanakYonergeMaddesi = string.IsNullOrWhiteSpace(dayanakYonergeMaddesi) ? null : dayanakYonergeMaddesi.Trim(),
            KararAnindakiGno = ogrenci.GenelNotOrtalamasi,
            KararAnindakiTamamlananAkts = (ozet?.TamamlananAkts ?? 0) + (ozet?.MuafAkts ?? 0),
            KararAnindakiHedefAkts = ozet?.HedefAkts ?? 0,
            SistemUyarisiOzeti = uyariOzeti,
            KarariVerenKullanici = User.Identity?.Name ?? "Koordinator",
            KilitliMi = true
        };

        // Öğrenci kaydı SİLİNMEZ; yalnızca program durumu güncellenir
        if (kararTuru == "Mezuniyet Onayı")
        {
            ogrenci.ProgramDurumu = "Mezun";
            ogrenci.BasvuruAcikMi = false;
        }
        else if (kararTuru == "Yan Dal Sertifikası")
        {
            ogrenci.ProgramDurumu = "Sertifika Aldı";
            ogrenci.BasvuruAcikMi = false;
        }
        else if (kararTuru == "Kayıt Silme")
        {
            ogrenci.ProgramDurumu = "Kaydı Silindi";
            ogrenci.BasvuruAcikMi = false;
            if (programTuru == "Yandal")
                ogrenci.AyniYandaldanKaydiSilindiMi = true; // Yandal Md. 7/11
        }
        else if (kararTuru == "İlişik Kesme - Yan Dal Geçiş Hakkı")
        {
            ogrenci.ProgramDurumu = "Yan Dal Geçiş Hakkı";
            ogrenci.BasvuruTuru = "Yandal";
            ogrenci.BasvuruAcikMi = true; // ÇAP Md. 8/1-g
        }

        _context.ProgramKararlaris.Add(karar);
        await _context.SaveChangesAsync();

        await _audit.KaydetAsync(
            "ProgramKararlari",
            karar.KararId,
            kararTuru,
            eskiDurum,
            new { ogrenci.ProgramDurumu, ogrenci.BasvuruTuru, karar.KararTuru, karar.KararNo, karar.KararAnindakiGno, karar.KararAnindakiTamamlananAkts },
            gerekce.Trim());

        TempData["Basari"] = $"{ogrenci.OgrenciNo} için '{kararTuru}' kararı kaydedildi, kilitlendi ve işlem kayıtlarına işlendi.";
        return RedirectToAction(nameof(Index));
    }

    // FORM01: Başvuru ve Yönerge Uygunluk Değerlendirme Formu (Yazdır / PDF)
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Form01(int ogrenciId)
    {
        var basvuru = await _context.Basvurulars
            .Include(b => b.Ogrenci).ThenInclude(o => o.AnaBolum)
            .Include(b => b.HedefBolum)
            .Where(b => b.OgrenciId == ogrenciId)
            .OrderByDescending(b => b.BasvuruTarihi)
            .FirstOrDefaultAsync();

        if (basvuru == null) return NotFound("Öğrenciye ait başvuru bulunamadı.");

        ViewBag.KuralKontrolleri = await _context.BasvuruKuralKontrolleris
            .Where(k => k.BasvuruId == basvuru.BasvuruId)
            .OrderBy(k => k.KontrolId)
            .ToListAsync();

        if (basvuru.KuralSurumId.HasValue)
        {
            ViewBag.KuralSurumu = await _context.YonergeKuralSurumleris
                .FirstOrDefaultAsync(s => s.SurumId == basvuru.KuralSurumId.Value);
        }

        return View(basvuru);
    }

    // FORM02: Kabul, Protokol Ders Takip ve AKTS Özet Formu (Yazdır / PDF)
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Form02(int ogrenciId)
    {
        var ogrenci = await _context.Ogrencilers
            .Include(o => o.AnaBolum)
            .FirstOrDefaultAsync(o => o.OgrenciId == ogrenciId);

        if (ogrenci == null) return NotFound();

        var secimler = await _context.OgrenciDersSecimleris
            .Include(s => s.Ders)
            .Include(s => s.Yuva)
            .Where(s => s.OgrenciId == ogrenciId && s.Durum != "İptal Edildi" && s.Durum != "Reddedildi")
            .OrderBy(s => s.Yuva != null ? s.Yuva.SiraNo : 999)
            .ThenBy(s => s.Ders != null ? s.Ders.DersKodu : "")
            .ToListAsync();

        ViewBag.Secimler = secimler;
        return View(ogrenci);
    }

    // FORM03: Mezuniyet / Yan Dal Sertifikası / Kayıt Silme Birim Yönetim Kurulu Karar Formu (Yazdır / PDF)
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Form03(int kararId)
    {
        var karar = await _context.ProgramKararlaris
            .Include(k => k.Ogrenci).ThenInclude(o => o.AnaBolum)
            .FirstOrDefaultAsync(k => k.KararId == kararId);

        if (karar == null) return NotFound();

        ViewBag.TamamlananDersler = await _context.OgrenciDersSecimleris
            .Include(s => s.Ders)
            .Include(s => s.Yuva)
            .Where(s => s.OgrenciId == karar.OgrenciId &&
                        s.Durum != "İptal Edildi" && s.Durum != "Reddedildi" &&
                        (s.AkademikDurum == "Başarılı" || s.AkademikDurum == "Muaf"))
            .OrderBy(s => s.Ders != null ? s.Ders.DersKodu : "")
            .ToListAsync();

        return View(karar);
    }
}