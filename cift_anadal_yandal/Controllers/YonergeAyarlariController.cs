using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using cift_anadal_yandal.Models;
using cift_anadal_yandal.Services;

namespace cift_anadal_yandal.Controllers;

public class YonergeKuralGirdiModel
{
    public string? KuralKodu { get; set; }
    public string? KuralAdi { get; set; }
    public string? YonergeMaddesi { get; set; }
    public string? SayisalDeger { get; set; }
    public string? Birim { get; set; }
    public string? Aciklama { get; set; }
}

public class YonergeMaddeGirdiModel
{
    public string? MaddeNo { get; set; }
    public string? Baslik { get; set; }
    public string? Metin { get; set; }
}

[Authorize(Roles = "Koordinator,BolumBaskani,Ogrenci")]
public class YonergeAyarlariController : Controller
{
    private readonly CiftAnadalYandalDbContext _context;
    private readonly IslemKaydiServisi _audit;

    public YonergeAyarlariController(CiftAnadalYandalDbContext context, IslemKaydiServisi audit)
    {
        _context = context;
        _audit = audit;
    }

    private static string MetinKirp(string metin, int maxUzunluk)
    {
        if (string.IsNullOrEmpty(metin) || metin.Length <= maxUzunluk) return metin;
        return metin.Substring(0, maxUzunluk - 3) + "...";
    }

    // Yönerge değişikliğinde Bölüm Başkanı ve ilgili programdaki aktif öğrencilere bildirim oluşturur
    private async Task YonergeBildirimleriGonderAsync(string programTuru, string baslik, string mesaj)
    {
        var simdi = DateTime.UtcNow.AddHours(3);
        string temizBaslik = MetinKirp(baslik.Trim(), 200);
        string temizMesaj = MetinKirp(mesaj.Trim(), 500);

        var baskanlar = await _context.Kullanicilars
            .AsNoTracking()
            .Where(k => k.Rol == "BolumBaskani")
            .Select(k => k.KullaniciAdi)
            .Distinct()
            .ToListAsync();

        var ogrenciler = await _context.Ogrencilers
            .AsNoTracking()
            .Where(o => o.AktifMi && (o.BasvuruTuru ?? "Çift Anadal") == programTuru)
            .Select(o => o.OgrenciNo)
            .Distinct()
            .ToListAsync();

        var bildirimler = new List<YonergeBildirimleri>(baskanlar.Count + ogrenciler.Count);

        foreach (var baskan in baskanlar)
        {
            bildirimler.Add(new YonergeBildirimleri
            {
                KullaniciAdi = baskan,
                Rol = "BolumBaskani",
                ProgramTuru = programTuru,
                Baslik = temizBaslik,
                Mesaj = temizMesaj,
                OkunduMu = false,
                OlusturmaTarihi = simdi
            });
        }

        foreach (var ogrNo in ogrenciler)
        {
            bildirimler.Add(new YonergeBildirimleri
            {
                KullaniciAdi = ogrNo,
                Rol = "Ogrenci",
                ProgramTuru = programTuru,
                Baslik = temizBaslik,
                Mesaj = temizMesaj,
                OkunduMu = false,
                OlusturmaTarihi = simdi
            });
        }

        if (bildirimler.Any())
        {
            _context.YonergeBildirimleris.AddRange(bildirimler);
            await _context.SaveChangesAsync();
        }
    }

    public async Task<IActionResult> Index(string? programTuru = null)
    {
        List<YonergeBildirimleri> okunmamisBildirimler = new();

        if (User.IsInRole("BolumBaskani") || User.IsInRole("Ogrenci"))
        {
            string kullaniciAdi = User.Identity?.Name ?? "";
            string rol = User.IsInRole("BolumBaskani") ? "BolumBaskani" : "Ogrenci";

            if (!string.IsNullOrWhiteSpace(kullaniciAdi))
            {
                okunmamisBildirimler = await _context.YonergeBildirimleris
                    .Where(b => b.KullaniciAdi == kullaniciAdi && b.Rol == rol && !b.OkunduMu)
                    .OrderByDescending(b => b.OlusturmaTarihi)
                    .ToListAsync();

                if (okunmamisBildirimler.Any())
                {
                    var simdi = DateTime.UtcNow.AddHours(3);
                    foreach (var bildirim in okunmamisBildirimler)
                    {
                        bildirim.OkunduMu = true;
                        bildirim.OkunmaTarihi = simdi;
                    }
                    await _context.SaveChangesAsync();
                }
            }
        }

        if (string.IsNullOrWhiteSpace(programTuru))
        {
            if (okunmamisBildirimler.Any())
            {
                programTuru = okunmamisBildirimler.First().ProgramTuru;
            }
            else if (User.IsInRole("Ogrenci"))
            {
                string? ogrNo = User.Identity?.Name;
                programTuru = await _context.Ogrencilers
                    .AsNoTracking()
                    .Where(o => o.OgrenciNo == ogrNo)
                    .Select(o => o.BasvuruTuru)
                    .FirstOrDefaultAsync() ?? "Çift Anadal";
            }
            else
            {
                programTuru = "Çift Anadal";
            }
        }

        var sorgu = _context.YonergeKuralSurumleris
            .Include(s => s.Kurallar)
            .Include(s => s.Maddeler)
            .Where(s => s.ProgramTuru == programTuru);

        // Öğrenciler yalnızca yürürlükteki güncel yönergeyi görür
        if (User.IsInRole("Ogrenci"))
        {
            sorgu = sorgu.Where(s => s.AktifMi);
        }

        var surumler = await sorgu
            .OrderByDescending(s => s.AktifMi)
            .ThenByDescending(s => s.SurumNo)
            .ToListAsync();

        ViewBag.ProgramTuru = programTuru;
        ViewBag.OkunmamisBildirimler = okunmamisBildirimler;
        return View(surumler);
    }

    // SOL MENÜ CANLI YÖNERGE BİLDİRİM ROZETİ (JSON)
    [HttpGet]
    [Authorize(Roles = "BolumBaskani,Ogrenci")]
    public async Task<IActionResult> OkunmamisBildirimSayisi()
    {
        string kullaniciAdi = User.Identity?.Name ?? "";
        string rol = User.IsInRole("BolumBaskani") ? "BolumBaskani" : "Ogrenci";

        int sayi = 0;
        if (!string.IsNullOrWhiteSpace(kullaniciAdi))
        {
            sayi = await _context.YonergeBildirimleris
                .CountAsync(b => b.KullaniciAdi == kullaniciAdi && b.Rol == rol && !b.OkunduMu);
        }

        return Json(new { sayi });
    }

    // Yeni kural kodunu kural adından güvenli ve benzersiz biçimde üretir
    private static string BenzersizKuralKoduUret(string kuralAdi, HashSet<string> kullanilanKodlar)
    {
        string temel = kuralAdi.Trim()
            .Replace("ç", "c").Replace("Ç", "C")
            .Replace("ğ", "g").Replace("Ğ", "G")
            .Replace("ı", "i").Replace("İ", "I")
            .Replace("ö", "o").Replace("Ö", "O")
            .Replace("ş", "s").Replace("Ş", "S")
            .Replace("ü", "u").Replace("Ü", "U")
            .ToUpperInvariant();

        temel = Regex.Replace(temel, @"[^A-Z0-9]+", "_").Trim('_');
        if (string.IsNullOrWhiteSpace(temel)) temel = "OZEL_KURAL";
        if (temel.Length > 40) temel = temel.Substring(0, 40).TrimEnd('_');

        string aday = temel;
        int sayac = 2;
        while (!kullanilanKodlar.Add(aday))
        {
            aday = $"{temel}_{sayac}";
            sayac++;
        }

        return aday;
    }

    // Yalnızca Yönerge Maddeleri değiştiğinde yeni sürüm oluşturur (mevcut sayısal kurallar aynen korunur)
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Koordinator")]
    public async Task<IActionResult> YeniSurumKaydet(
        string programTuru,
        DateTime senatoKararTarihi,
        string senatoKararNo,
        string degisiklikGerekcesi,
        List<YonergeMaddeGirdiModel>? maddeler)
    {
        TempData["AktifSekme"] = "maddeler";

        if (senatoKararTarihi == default || string.IsNullOrWhiteSpace(degisiklikGerekcesi) || string.IsNullOrWhiteSpace(senatoKararNo))
        {
            TempData["Hata"] = "Senato karar tarihi, karar numarası ve değişiklik gerekçesi zorunludur.";
            return RedirectToAction(nameof(Index), new { programTuru });
        }

        if (maddeler == null || !maddeler.Any())
        {
            TempData["Hata"] = "Yeni sürümde en az bir yönerge maddesi bulunmalıdır.";
            return RedirectToAction(nameof(Index), new { programTuru });
        }

        var aktifSurumler = await _context.YonergeKuralSurumleris
            .Include(s => s.Kurallar)
            .Include(s => s.Maddeler)
            .Where(s => s.ProgramTuru == programTuru && s.AktifMi)
            .OrderByDescending(s => s.SurumNo)
            .ToListAsync();

        var eskiSurum = aktifSurumler.FirstOrDefault();
        if (eskiSurum == null) return NotFound();

        int enYuksekSurumNo = await _context.YonergeKuralSurumleris
            .Where(s => s.ProgramTuru == programTuru)
            .MaxAsync(s => s.SurumNo);

        var yeniMaddeler = new List<YonergeMaddeleri>();
        int siraNo = 1;

        foreach (var madde in maddeler)
        {
            string maddeNo = madde.MaddeNo?.Trim() ?? "";
            string baslik = madde.Baslik?.Trim() ?? "";
            string metin = madde.Metin?.Trim() ?? "";

            if (string.IsNullOrWhiteSpace(maddeNo) ||
                string.IsNullOrWhiteSpace(baslik) ||
                string.IsNullOrWhiteSpace(metin))
            {
                TempData["Hata"] = "Tüm yönerge maddelerinde Madde No, Başlık ve Madde Metni alanları zorunludur.";
                return RedirectToAction(nameof(Index), new { programTuru });
            }

            yeniMaddeler.Add(new YonergeMaddeleri
            {
                SiraNo = siraNo++,
                MaddeNo = maddeNo,
                Baslik = baslik,
                Metin = metin
            });
        }

        var kopyalananKurallar = eskiSurum.Kurallar
            .OrderBy(k => k.KuralId)
            .Select(k => new YonergeKurallari
            {
                KuralKodu = k.KuralKodu,
                KuralAdi = k.KuralAdi,
                YonergeMaddesi = k.YonergeMaddesi,
                SayisalDeger = k.SayisalDeger,
                Birim = k.Birim,
                Aciklama = k.Aciklama
            })
            .ToList();

        foreach (var s in aktifSurumler)
        {
            s.AktifMi = false;
        }

        var yeniSurum = new YonergeKuralSurumleri
        {
            ProgramTuru = programTuru,
            SurumNo = enYuksekSurumNo + 1,
            YonergeAdi = eskiSurum.YonergeAdi,
            SenatoKararTarihi = senatoKararTarihi,
            SenatoKararNo = senatoKararNo.Trim(),
            AktifMi = true,
            DegisiklikGerekcesi = degisiklikGerekcesi.Trim(),
            OlusturanKullanici = User.Identity?.Name ?? "Koordinator",
            OlusturmaTarihi = DateTime.UtcNow.AddHours(3),
            Kurallar = kopyalananKurallar,
            Maddeler = yeniMaddeler
        };

        try
        {
            var strategy = _context.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await _context.Database.BeginTransactionAsync();

                _context.YonergeKuralSurumleris.Add(yeniSurum);
                await _context.SaveChangesAsync();

                await _audit.KaydetAsync(
                    "YonergeKuralSurumleri",
                    yeniSurum.SurumId,
                    "KuralSurum",
                    new
                    {
                        EskiSurumNo = eskiSurum.SurumNo,
                        EskiKarar = eskiSurum.SenatoKararNo,
                        MaddeSayisi = eskiSurum.Maddeler.Count,
                        Maddeler = eskiSurum.Maddeler.OrderBy(m => m.SiraNo).Select(m => new { m.MaddeNo, m.Baslik, m.Metin }).ToList()
                    },
                    new
                    {
                        YeniSurumNo = yeniSurum.SurumNo,
                        YeniKarar = yeniSurum.SenatoKararNo,
                        MaddeSayisi = yeniSurum.Maddeler.Count,
                        Maddeler = yeniSurum.Maddeler.OrderBy(m => m.SiraNo).Select(m => new { m.MaddeNo, m.Baslik, m.Metin }).ToList()
                    },
                    degisiklikGerekcesi.Trim());

                await transaction.CommitAsync();
            });

            await YonergeBildirimleriGonderAsync(
                programTuru,
                $"{programTuru} Yönergesi Güncellendi (v{yeniSurum.SurumNo})",
                $"Senato Kararı: {yeniSurum.SenatoKararNo} ({yeniSurum.SenatoKararTarihi:dd.MM.yyyy}) — {yeniSurum.DegisiklikGerekcesi}");
        }
        catch (Exception ex)
        {
            TempData["Hata"] = $"Yönerge sürümü veya işlem kaydı veritabanına yazılamadı: {ex.InnerException?.Message ?? ex.Message}";
            return RedirectToAction(nameof(Index), new { programTuru });
        }

        TempData["Basari"] = $"{programTuru} için Sürüm v{yeniSurum.SurumNo} ({yeniMaddeler.Count} madde) yayınlandı; Bölüm Başkanı ve ilgili öğrencilere bildirim gönderildi.";
        return RedirectToAction(nameof(Index), new { programTuru });
    }

    // Sayısal otomatik kontrol kurallarını yeni sürüm oluşturmadan doğrudan mevcut aktif sürüm üzerinde günceller
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Koordinator")]
    public async Task<IActionResult> SayisalKurallariKaydet(
        string programTuru,
        List<YonergeKuralGirdiModel>? kurallar)
    {
        TempData["AktifSekme"] = "kurallar";

        if (kurallar == null || !kurallar.Any())
        {
            TempData["Hata"] = "En az bir sayısal sistem kuralı bulunmalıdır.";
            return RedirectToAction(nameof(Index), new { programTuru });
        }

        var aktifSurum = await _context.YonergeKuralSurumleris
            .Include(s => s.Kurallar)
            .Where(s => s.ProgramTuru == programTuru && s.AktifMi)
            .OrderByDescending(s => s.SurumNo)
            .FirstOrDefaultAsync();

        if (aktifSurum == null) return NotFound();

        var eskiKurallarOzet = aktifSurum.Kurallar
            .OrderBy(x => x.KuralId)
            .Select(x => new { x.KuralKodu, x.KuralAdi, x.SayisalDeger, x.Birim, x.YonergeMaddesi, x.Aciklama })
            .ToList();

        var dogrulanmisGirdiler = new List<(string KuralKodu, string KuralAdi, string YonergeMaddesi, decimal SayisalDeger, string Birim, string? Aciklama)>();
        var kullanilanKodlar = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var girdi in kurallar)
        {
            string kuralAdi = girdi.KuralAdi?.Trim() ?? "";
            string yonergeMaddesi = girdi.YonergeMaddesi?.Trim() ?? "";
            string hamDeger = girdi.SayisalDeger?.Trim() ?? "";
            string birim = girdi.Birim?.Trim() ?? "";
            string? aciklama = string.IsNullOrWhiteSpace(girdi.Aciklama) ? null : girdi.Aciklama.Trim();

            if (string.IsNullOrWhiteSpace(kuralAdi) ||
                string.IsNullOrWhiteSpace(yonergeMaddesi) ||
                string.IsNullOrWhiteSpace(hamDeger) ||
                string.IsNullOrWhiteSpace(birim))
            {
                TempData["Hata"] = "Tüm sayısal kural satırlarında Kural Adı, Yönerge Maddesi, Sayısal Değer ve Birim alanları zorunludur.";
                return RedirectToAction(nameof(Index), new { programTuru });
            }

            string temizDeger = hamDeger.Replace(',', '.');
            if (!decimal.TryParse(temizDeger, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal sayisalDeger))
            {
                TempData["Hata"] = $"'{kuralAdi}' kuralı için girilen '{hamDeger}' değeri geçerli bir sayı değil.";
                return RedirectToAction(nameof(Index), new { programTuru });
            }

            string kuralKodu = girdi.KuralKodu?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(kuralKodu) || !kullanilanKodlar.Add(kuralKodu))
            {
                kuralKodu = BenzersizKuralKoduUret(kuralAdi, kullanilanKodlar);
            }

            dogrulanmisGirdiler.Add((kuralKodu, kuralAdi, yonergeMaddesi, sayisalDeger, birim, aciklama));
        }

        var mevcutHarita = aktifSurum.Kurallar
            .GroupBy(k => k.KuralKodu, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var korunanKodlar = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in dogrulanmisGirdiler)
        {
            korunanKodlar.Add(item.KuralKodu);

            if (mevcutHarita.TryGetValue(item.KuralKodu, out var mevcutKural))
            {
                mevcutKural.KuralAdi = item.KuralAdi;
                mevcutKural.YonergeMaddesi = item.YonergeMaddesi;
                mevcutKural.SayisalDeger = item.SayisalDeger;
                mevcutKural.Birim = item.Birim;
                mevcutKural.Aciklama = item.Aciklama;
            }
            else
            {
                aktifSurum.Kurallar.Add(new YonergeKurallari
                {
                    KuralKodu = item.KuralKodu,
                    KuralAdi = item.KuralAdi,
                    YonergeMaddesi = item.YonergeMaddesi,
                    SayisalDeger = item.SayisalDeger,
                    Birim = item.Birim,
                    Aciklama = item.Aciklama
                });
            }
        }

        var silinecekler = aktifSurum.Kurallar
            .Where(k => !korunanKodlar.Contains(k.KuralKodu))
            .ToList();

        foreach (var silinecek in silinecekler)
        {
            aktifSurum.Kurallar.Remove(silinecek);
            _context.Remove(silinecek);
        }

        try
        {
            var strategy = _context.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await _context.Database.BeginTransactionAsync();

                await _context.SaveChangesAsync();

                var yeniKurallarOzet = aktifSurum.Kurallar
                    .OrderBy(x => x.KuralId)
                    .Select(x => new { x.KuralKodu, x.KuralAdi, x.SayisalDeger, x.Birim, x.YonergeMaddesi, x.Aciklama })
                    .ToList();

                await _audit.KaydetAsync(
                    "YonergeKuralSurumleri",
                    aktifSurum.SurumId,
                    "SayisalKuralGuncelle",
                    new { aktifSurum.SurumNo, Kurallar = eskiKurallarOzet },
                    new { aktifSurum.SurumNo, Kurallar = yeniKurallarOzet },
                    $"{programTuru} (v{aktifSurum.SurumNo}) sayısal otomatik kontrol kuralları güncellendi");

                await transaction.CommitAsync();
            });
        }
        catch (Exception ex)
        {
            TempData["Hata"] = $"Sayısal kurallar kaydedilemedi: {ex.InnerException?.Message ?? ex.Message}";
            return RedirectToAction(nameof(Index), new { programTuru });
        }

        TempData["Basari"] = $"{programTuru} (v{aktifSurum.SurumNo}) sayısal otomatik kontrol kuralları güncellendi.";
        return RedirectToAction(nameof(Index), new { programTuru });
    }
}