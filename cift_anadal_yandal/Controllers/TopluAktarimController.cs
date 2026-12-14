using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using cift_anadal_yandal.Models;
using cift_anadal_yandal.Services;

namespace cift_anadal_yandal.Controllers;

[Authorize(Roles = "Koordinator")]
public class TopluAktarimController : Controller
{
    private readonly CiftAnadalYandalDbContext _context;
    private readonly IslemKaydiServisi _audit;
    private readonly DosyaGuvenlikServisi _dosyaGuvenlik;

    public TopluAktarimController(
        CiftAnadalYandalDbContext context,
        IslemKaydiServisi audit,
        DosyaGuvenlikServisi dosyaGuvenlik)
    {
        _context = context;
        _audit = audit;
        _dosyaGuvenlik = dosyaGuvenlik;
    }

    public IActionResult Index()
    {
        return View();
    }

    // Mevcut öğrenciler için örnek CSV şablonu
    public IActionResult SablonIndir()
    {
        var sb = new StringBuilder();
        sb.AppendLine("OgrenciNo;Ad;Soyad;GNO;AnaBolumAdi;BasvuruTuru;MevcutYariyil;ProgramSuresiYil;BasariSirasiYuzde;KayitTarihi;GeciciSifre");
        sb.AppendLine("223301001;Ahmet;Yilmaz;3.15;Elektrik-Elektronik Mühendisliği;Çift Anadal;5;4;12.5;2025-09-15;Sifre1234!");
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(),
            "text/csv", "mevcut_ogrenciler_sablon.csv");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> OgrenciCsvYukle(IFormFile csvDosyasi, string gerekce)
    {
        if (string.IsNullOrWhiteSpace(gerekce))
        {
            TempData["Hata"] = "Toplu aktarım için gerekçe (ör. 2025-2026 mevcut kayıtlı öğrenciler) zorunludur.";
            return RedirectToAction(nameof(Index));
        }

        // Boyut (2 MB), satır üst sınırı (1000), satır uzunluğu ve ikili dosya (binary) kontrolü
        var csvSonuc = await _dosyaGuvenlik.CsvInceleVeSatirlariOkuAsync(csvDosyasi);
        if (!csvSonuc.Basarili)
        {
            TempData["Hata"] = csvSonuc.Hata;
            return RedirectToAction(nameof(Index));
        }

        var bolumler = await _context.Bolumlers.ToListAsync();
        var hedefBm = bolumler.FirstOrDefault(b => b.BolumAdi.Contains("Bilgisayar"));
        var hasher = new PasswordHasher<Kullanicilar>();
        var simdi = DateTime.UtcNow.AddHours(3);

        int eklenen = 0;
        var hatalar = new List<string>();

        foreach (var (satirNo, satir) in csvSonuc.Satirlar)
        {
            var parca = satir.Split(';');
            if (parca.Length < 11)
            {
                hatalar.Add($"Satır {satirNo}: Eksik sütun (11 sütun bekleniyor).");
                continue;
            }

            string ogrNo = parca[0].Trim();
            string geciciSifre = parca[10].Trim();

            // 1. Öğrenci numarası kuralı (9 hane, 0 ile başlamaz)
            if (!GirisDogrulama.OgrenciNoGecerliMi(ogrNo, out string noHata))
            {
                hatalar.Add($"Satır {satirNo} ({ogrNo}): {noHata}");
                continue;
            }

            // 2. Şifre kuralı (8–64 karakter, güvenli özel karakter izni, öğrenci numarası yasak)
            if (!GirisDogrulama.SifreGecerliMi(geciciSifre, out string sifreHata, ogrNo))
            {
                hatalar.Add($"Satır {satirNo} ({ogrNo}): {sifreHata}");
                continue;
            }

            if (await _context.Ogrencilers.AnyAsync(o => o.OgrenciNo == ogrNo))
            {
                hatalar.Add($"Satır {satirNo} ({ogrNo}): Öğrenci zaten sistemde kayıtlı, atlandı.");
                continue;
            }

            if (!KararUyariServisi.GnoAyristir(parca[3], zorunlu: true, out decimal? gnoDegeri, out string gnoHata))
            {
                hatalar.Add($"Satır {satirNo} ({ogrNo}): {gnoHata}");
                continue;
            }

            var anaBolum = bolumler.FirstOrDefault(b => b.BolumAdi.Equals(parca[4].Trim(), StringComparison.OrdinalIgnoreCase));
            DateTime kayitTarihi = DateTime.TryParse(parca[9].Trim(), out var dt) ? dt : simdi;
            decimal? yuzde = decimal.TryParse(parca[8].Trim().Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out var y) ? y : null;

            if (!int.TryParse(parca[6].Trim(), out int yy) || yy < 1 || yy > 12)
            {
                hatalar.Add($"Satır {satirNo} ({ogrNo}): MevcutYariyil 1 ile 12 arasında tam sayı olmalıdır.");
                continue;
            }

            if (!int.TryParse(parca[7].Trim(), out int ps) || ps < 2 || ps > 6)
            {
                hatalar.Add($"Satır {satirNo} ({ogrNo}): ProgramSuresiYil 2 ile 6 arasında tam sayı olmalıdır.");
                continue;
            }

            var ogrenci = new Ogrenciler
            {
                OgrenciNo = ogrNo,
                Ad = parca[1].Trim(),
                Soyad = parca[2].Trim(),
                GenelNotOrtalamasi = gnoDegeri!.Value,
                AnaBolumId = anaBolum?.BolumId,
                BasvuruTuru = parca[5].Trim(),
                MevcutYariyil = yy,
                ProgramSuresiYil = ps,
                BasariSirasiYuzde = yuzde,
                BasvuruAcikMi = false,
                AktifMi = true,
                GeriyeDonukKayitMi = true,
                KayitTarihi = kayitTarihi
            };

            _context.Ogrencilers.Add(ogrenci);
            await _context.SaveChangesAsync();

            if (!await _context.Kullanicilars.AnyAsync(k => k.KullaniciAdi == ogrNo))
            {
                var kullanici = new Kullanicilar { KullaniciAdi = ogrNo, Rol = "Ogrenci" };
                kullanici.Sifre = hasher.HashPassword(kullanici, geciciSifre);
                _context.Kullanicilars.Add(kullanici);
            }

            var basvuru = new Basvurular
            {
                OgrenciId = ogrenci.OgrenciId,
                HedefBolumId = hedefBm?.BolumId,
                BasvuruTuru = ogrenci.BasvuruTuru,
                BasvuruTarihi = kayitTarihi,
                Durum = "Onaylandı ve Kilitli",
                KilitliMi = true,
                GeriyeDonukMu = true,
                Gerekce = $"Toplu CSV Aktarımı: {gerekce.Trim()}",
                SonGuncellemeTarihi = simdi
            };
            _context.Basvurulars.Add(basvuru);
            await _context.SaveChangesAsync();

            await _audit.KaydetAsync("Ogrenciler", ogrenci.OgrenciId, "CsvAktarim", null,
                new { ogrenci.OgrenciNo, ogrenci.Ad, ogrenci.Soyad, ogrenci.BasvuruTuru, KayitTarihi = kayitTarihi }, gerekce.Trim());

            eklenen++;
        }

        if (eklenen > 0)
        {
            TempData["Basari"] = $"{eklenen} mevcut öğrenci geriye dönük olarak başarıyla aktarıldı.";
        }
        if (hatalar.Any())
        {
            TempData["Hata"] = string.Join(" | ", hatalar);
        }

        return RedirectToAction(nameof(Index));
    }
}