using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using cift_anadal_yandal.Models;
using cift_anadal_yandal.Services;

namespace cift_anadal_yandal.Controllers
{
    [Authorize(Roles = "Ogrenci,Koordinator")]
    public class MesajlarController : Controller
    {
        private const int MaksimumMesajUzunlugu = 2000;

        private readonly CiftAnadalYandalDbContext _context;
        private readonly DosyaGuvenlikServisi _dosyaGuvenlik;
        private readonly IslemKaydiServisi _audit;

        public MesajlarController(
            CiftAnadalYandalDbContext context,
            DosyaGuvenlikServisi dosyaGuvenlik,
            IslemKaydiServisi audit)
        {
            _context = context;
            _dosyaGuvenlik = dosyaGuvenlik;
            _audit = audit;
        }

        // ÖĞRENCİNİN KENDİ MESAJLAŞMA EKRANI (Koordinatörden gelenleri otomatik okundu işaretler)
        [Authorize(Roles = "Ogrenci")]
        public async Task<IActionResult> Index()
        {
            var ogrenciNo = User.Identity?.Name;
            var ogrenci = await _context.Ogrencilers
                .Include(o => o.AnaBolum)
                .FirstOrDefaultAsync(o => o.OgrenciNo == ogrenciNo);

            if (ogrenci == null) return Unauthorized();

            var mesajlar = await _context.Mesajlars
                .Where(m => m.OgrenciId == ogrenci.OgrenciId)
                .OrderBy(m => m.GonderimTarihi)
                .ToListAsync();

            var simdi = DateTime.UtcNow.AddHours(3);
            var okunmamislar = mesajlar.Where(m => m.GonderenRol == "Koordinator" && !m.OkunduMu).ToList();
            if (okunmamislar.Any())
            {
                foreach (var m in okunmamislar)
                {
                    m.OkunduMu = true;
                    m.OkunmaTarihi = simdi;
                }
                await _context.SaveChangesAsync();
            }

            ViewBag.Ogrenci = ogrenci;
            return View(mesajlar);
        }

        // ÖĞRENCİNİN KOORDİNATÖRE MESAJ VE/VEYA EK DOSYA GÖNDERMESİ
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Ogrenci")]
        public async Task<IActionResult> OgrenciMesajGonder(string? mesajMetni, IFormFile? ekDosya)
        {
            var ogrenciNo = User.Identity?.Name;
            var ogrenci = await _context.Ogrencilers.FirstOrDefaultAsync(o => o.OgrenciNo == ogrenciNo);
            if (ogrenci == null) return Unauthorized();

            bool metinVar = !string.IsNullOrWhiteSpace(mesajMetni);
            bool dosyaVar = ekDosya != null && ekDosya.Length > 0;

            if (!metinVar && !dosyaVar)
            {
                TempData["Hata"] = "Lütfen bir mesaj yazınız veya ek dosya seçiniz.";
                return RedirectToAction(nameof(Index));
            }

            if (metinVar && mesajMetni!.Trim().Length > MaksimumMesajUzunlugu)
            {
                TempData["Hata"] = $"Mesaj metni en fazla {MaksimumMesajUzunlugu} karakter olabilir.";
                return RedirectToAction(nameof(Index));
            }

            DosyaKayitSonucu? ekSonuc = null;
            if (dosyaVar)
            {
                ekSonuc = await _dosyaGuvenlik.InceleVeKaydetAsync(
                    ekDosya,
                    "MesajEkleri",
                    $"Ogr_{ogrenci.OgrenciNo}",
                    gorselIzniVar: true);

                if (!ekSonuc.Basarili)
                {
                    TempData["Hata"] = ekSonuc.Hata;
                    return RedirectToAction(nameof(Index));
                }
            }

            var yeniMesaj = new Mesajlar
            {
                OgrenciId = ogrenci.OgrenciId,
                GonderenRol = "Ogrenci",
                GonderenAd = $"{ogrenci.Ad} {ogrenci.Soyad} ({ogrenci.OgrenciNo})",
                MesajMetni = metinVar ? mesajMetni!.Trim() : "[Ek dosya gönderildi]",
                GonderimTarihi = DateTime.UtcNow.AddHours(3),
                OkunduMu = false,
                EkDosyaAdi = ekSonuc?.DepolananDosyaAdi,
                EkOrijinalAd = ekSonuc?.OrijinalDosyaAdi,
                EkBoyutByte = ekSonuc?.BoyutByte,
                EkSha256 = ekSonuc?.Sha256Ozet
            };

            _context.Mesajlars.Add(yeniMesaj);
            await _context.SaveChangesAsync();

            if (ekSonuc != null)
            {
                await _audit.KaydetAsync(
                    "Mesajlar",
                    yeniMesaj.MesajId,
                    "MesajEkiYukle",
                    null,
                    new { yeniMesaj.OgrenciId, yeniMesaj.EkOrijinalAd, yeniMesaj.EkBoyutByte, yeniMesaj.EkSha256 },
                    "Öğrenci mesaja dosya eki yükledi");
            }

            return RedirectToAction(nameof(Index));
        }

        // KOORDİNATÖRÜN TÜM ÖĞRENCİ MESAJLARINI VE OKUNMAMIŞ SAYILARINI GÖRDÜĞÜ PANEL
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> Panel()
        {
            var ogrenciler = await _context.Ogrencilers
                .Include(o => o.AnaBolum)
                .ToListAsync();

            var tumMesajlar = await _context.Mesajlars.ToListAsync();

            // Okunmamış mesajı olan öğrenciler en üstte, ardından en son mesaj tarihine göre sırala
            var siraliOgrenciler = ogrenciler
                .OrderByDescending(o => tumMesajlar.Any(m => m.OgrenciId == o.OgrenciId && m.GonderenRol == "Ogrenci" && !m.OkunduMu))
                .ThenByDescending(o => tumMesajlar
                    .Where(m => m.OgrenciId == o.OgrenciId)
                    .Select(m => (DateTime?)m.GonderimTarihi)
                    .Max() ?? DateTime.MinValue)
                .ThenBy(o => o.Ad)
                .ToList();

            ViewBag.TumMesajlar = tumMesajlar;
            return View(siraliOgrenciler);
        }

        // KOORDİNATÖRÜN SEÇİLEN ÖĞRENCİ İLE SOHBET EKRANI (Öğrenciden gelenleri okundu işaretler)
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> Sohbet(int ogrenciId)
        {
            var ogrenci = await _context.Ogrencilers
                .Include(o => o.AnaBolum)
                .FirstOrDefaultAsync(o => o.OgrenciId == ogrenciId);

            if (ogrenci == null) return NotFound();

            var mesajlar = await _context.Mesajlars
                .Where(m => m.OgrenciId == ogrenciId)
                .OrderBy(m => m.GonderimTarihi)
                .ToListAsync();

            var simdi = DateTime.UtcNow.AddHours(3);
            var okunmamislar = mesajlar.Where(m => m.GonderenRol == "Ogrenci" && !m.OkunduMu).ToList();
            if (okunmamislar.Any())
            {
                foreach (var m in okunmamislar)
                {
                    m.OkunduMu = true;
                    m.OkunmaTarihi = simdi;
                }
                await _context.SaveChangesAsync();
            }

            ViewBag.Ogrenci = ogrenci;
            return View(mesajlar);
        }

        // KOORDİNATÖRÜN ÖĞRENCİYE MESAJ VE/VEYA EK DOSYA GÖNDERMESİ
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> KoordinatorMesajGonder(int ogrenciId, string? mesajMetni, IFormFile? ekDosya)
        {
            var ogrenci = await _context.Ogrencilers.FindAsync(ogrenciId);
            if (ogrenci == null) return NotFound();

            bool metinVar = !string.IsNullOrWhiteSpace(mesajMetni);
            bool dosyaVar = ekDosya != null && ekDosya.Length > 0;

            if (!metinVar && !dosyaVar)
            {
                TempData["Hata"] = "Lütfen bir mesaj yazınız veya ek dosya seçiniz.";
                return RedirectToAction(nameof(Sohbet), new { ogrenciId });
            }

            if (metinVar && mesajMetni!.Trim().Length > MaksimumMesajUzunlugu)
            {
                TempData["Hata"] = $"Mesaj metni en fazla {MaksimumMesajUzunlugu} karakter olabilir.";
                return RedirectToAction(nameof(Sohbet), new { ogrenciId });
            }

            DosyaKayitSonucu? ekSonuc = null;
            if (dosyaVar)
            {
                ekSonuc = await _dosyaGuvenlik.InceleVeKaydetAsync(
                    ekDosya,
                    "MesajEkleri",
                    $"Koor_{ogrenci.OgrenciNo}",
                    gorselIzniVar: true);

                if (!ekSonuc.Basarili)
                {
                    TempData["Hata"] = ekSonuc.Hata;
                    return RedirectToAction(nameof(Sohbet), new { ogrenciId });
                }
            }

            var yeniMesaj = new Mesajlar
            {
                OgrenciId = ogrenciId,
                GonderenRol = "Koordinator",
                GonderenAd = $"ÇAP/Yandal Koordinatörü ({User.Identity?.Name})",
                MesajMetni = metinVar ? mesajMetni!.Trim() : "[Ek dosya gönderildi]",
                GonderimTarihi = DateTime.UtcNow.AddHours(3),
                OkunduMu = false,
                EkDosyaAdi = ekSonuc?.DepolananDosyaAdi,
                EkOrijinalAd = ekSonuc?.OrijinalDosyaAdi,
                EkBoyutByte = ekSonuc?.BoyutByte,
                EkSha256 = ekSonuc?.Sha256Ozet
            };

            _context.Mesajlars.Add(yeniMesaj);
            await _context.SaveChangesAsync();

            if (ekSonuc != null)
            {
                await _audit.KaydetAsync(
                    "Mesajlar",
                    yeniMesaj.MesajId,
                    "MesajEkiYukle",
                    null,
                    new { yeniMesaj.OgrenciId, yeniMesaj.EkOrijinalAd, yeniMesaj.EkBoyutByte, yeniMesaj.EkSha256 },
                    "Koordinatör mesaja dosya eki yükledi");
            }

            return RedirectToAction(nameof(Sohbet), new { ogrenciId });
        }

        // MESAJ EKİ İNDİRME / GÖRÜNTÜLEME (IDOR + Path Traversal + Önbellek Korumalı)
        [HttpGet]
        public async Task<IActionResult> EkIndir(int mesajId)
        {
            var mesaj = await _context.Mesajlars
                .Include(m => m.Ogrenci)
                .FirstOrDefaultAsync(m => m.MesajId == mesajId);

            if (mesaj == null || string.IsNullOrWhiteSpace(mesaj.EkDosyaAdi))
                return NotFound();

            if (User.IsInRole("Ogrenci") && mesaj.Ogrenci?.OgrenciNo != User.Identity?.Name)
                return Forbid();

            string? tamYol = _dosyaGuvenlik.GuvenliDosyaYoluBul(mesaj.EkDosyaAdi, "MesajEkleri");
            if (tamYol == null)
                return NotFound("Mesaj eki sunucuda bulunamadı.");

            string uzanti = Path.GetExtension(mesaj.EkDosyaAdi).ToLowerInvariant();
            string icerikTuru = uzanti switch
            {
                ".pdf" => "application/pdf",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                _ => "application/octet-stream"
            };

            Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
            Response.Headers["Pragma"] = "no-cache";

            return PhysicalFile(tamYol, icerikTuru, enableRangeProcessing: true);
        }

        // ÜST MENÜ CANLI YENİ MESAJ BİLDİRİM ROZETİ (JSON)
        [HttpGet]
        public async Task<IActionResult> OkunmamisSayisi()
        {
            int sayi = 0;

            if (User.IsInRole("Ogrenci"))
            {
                var ogrenciNo = User.Identity?.Name;
                var ogrenciId = await _context.Ogrencilers
                    .Where(o => o.OgrenciNo == ogrenciNo)
                    .Select(o => (int?)o.OgrenciId)
                    .FirstOrDefaultAsync();

                if (ogrenciId.HasValue)
                {
                    sayi = await _context.Mesajlars
                        .CountAsync(m => m.OgrenciId == ogrenciId.Value && m.GonderenRol == "Koordinator" && !m.OkunduMu);
                }
            }
            else if (User.IsInRole("Koordinator"))
            {
                sayi = await _context.Mesajlars
                    .CountAsync(m => m.GonderenRol == "Ogrenci" && !m.OkunduMu);
            }

            return Json(new { sayi });
        }
    }
}