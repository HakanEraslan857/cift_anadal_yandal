using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using cift_anadal_yandal.Models;
using cift_anadal_yandal.Services;

namespace cift_anadal_yandal.Controllers;

[Authorize]
public class BelgelerController : Controller
{
    private readonly CiftAnadalYandalDbContext _context;
    private readonly DosyaGuvenlikServisi _dosyaGuvenlik;
    private readonly IslemKaydiServisi _audit;

    public BelgelerController(
        CiftAnadalYandalDbContext context,
        DosyaGuvenlikServisi dosyaGuvenlik,
        IslemKaydiServisi audit)
    {
        _context = context;
        _dosyaGuvenlik = dosyaGuvenlik;
        _audit = audit;
    }

    // GET: Belgeler (Öğrenci kendi arşivini & taleplerini; Koordinatör/Bölüm Başkanı öğrenci bazlı listeyi görür)
    public async Task<IActionResult> Index(int? ogrenciId, string? ogrenciNo)
    {
        var aktifTranskript = await _context.DonemSonuTranskriptDonemleris
            .Where(d => d.AktifMi)
            .OrderByDescending(d => d.OlusturmaTarihi)
            .FirstOrDefaultAsync();

        ViewBag.AktifTranskript = aktifTranskript;

        if (User.IsInRole("Ogrenci"))
        {
            var mevcutOgrNo = User.Identity?.Name;
            var ogrenci = await _context.Ogrencilers.FirstOrDefaultAsync(o => o.OgrenciNo == mevcutOgrNo);
            if (ogrenci == null) return Unauthorized();

            var belgeler = await _context.Belgelers
                .Include(b => b.Ogrenci)
                .Where(b => b.OgrenciId == ogrenci.OgrenciId)
                .OrderByDescending(b => b.YuklemeTarihi)
                .ToListAsync();

            var talepler = await _context.BelgeTalepleris
                .Where(t => t.OgrenciId == ogrenci.OgrenciId)
                .OrderBy(t => t.Durum != "Bekliyor")
                .ThenByDescending(t => t.OlusturmaTarihi)
                .ToListAsync();

            ViewBag.Ogrenci = ogrenci;
            ViewBag.Talepler = talepler;
            return View(belgeler);
        }

        // Koordinatör ve Bölüm Başkanı görünümü
        var ogrenciler = await _context.Ogrencilers
            .Where(o => o.AktifMi)
            .OrderBy(o => o.OgrenciNo)
            .ToListAsync();

        var tumBelgeler = await _context.Belgelers
            .Include(b => b.Ogrenci)
            .OrderByDescending(b => b.YuklemeTarihi)
            .ToListAsync();

        var tumTalepler = await _context.BelgeTalepleris
            .Include(t => t.Ogrenci)
            .OrderByDescending(t => t.KarsilanmaTarihi ?? t.OlusturmaTarihi)
            .ToListAsync();

        string? arananNo = string.IsNullOrWhiteSpace(ogrenciNo) ? null : ogrenciNo.Trim();
        int? acikOgrenciId = TempData["AcikOgrenciId"] as int?;

        if (ogrenciId.HasValue)
        {
            acikOgrenciId ??= ogrenciId.Value;
            if (string.IsNullOrEmpty(arananNo))
            {
                arananNo = ogrenciler.FirstOrDefault(o => o.OgrenciId == ogrenciId.Value)?.OgrenciNo
                           ?? tumBelgeler.FirstOrDefault(b => b.OgrenciId == ogrenciId.Value)?.Ogrenci?.OgrenciNo
                           ?? tumTalepler.FirstOrDefault(t => t.OgrenciId == ogrenciId.Value)?.Ogrenci?.OgrenciNo;
            }
        }

        ViewBag.Ogrenciler = ogrenciler;
        ViewBag.SeciliOgrenciId = ogrenciId;
        ViewBag.ArananOgrenciNo = arananNo;
        ViewBag.AcikOgrenciId = acikOgrenciId;
        ViewBag.Talepler = tumTalepler;
        ViewBag.YeniYuklenenTalepler = tumTalepler
            .Where(t => t.Durum == "Yüklendi")
            .OrderByDescending(t => t.KarsilanmaTarihi ?? t.OlusturmaTarihi)
            .ToList();

        return View(tumBelgeler);
    }

    // POST: Belgeler/BelgeYukle (Yeni sürüm oluşturur, eski sürümü arşivler — silme yok!)
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Ogrenci,Koordinator")]
    public async Task<IActionResult> BelgeYukle(
        int? ogrenciId,
        string? ogrenciNo,
        string belgeTuru,
        string? donemAdi,
        int? talepId,
        IFormFile dosya,
        string? aciklama)
    {
        Ogrenciler? hedefOgrenci = null;

        if (User.IsInRole("Ogrenci"))
        {
            hedefOgrenci = await _context.Ogrencilers.FirstOrDefaultAsync(o => o.OgrenciNo == User.Identity!.Name);
            if (hedefOgrenci == null) return Unauthorized();
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(ogrenciNo))
            {
                string temizOgrNo = ogrenciNo.Trim();
                hedefOgrenci = await _context.Ogrencilers.FirstOrDefaultAsync(o => o.OgrenciNo == temizOgrNo);
            }
            else if (ogrenciId.HasValue)
            {
                hedefOgrenci = await _context.Ogrencilers.FindAsync(ogrenciId.Value);
            }

            if (hedefOgrenci == null)
            {
                TempData["Hata"] = string.IsNullOrWhiteSpace(ogrenciNo)
                    ? "Belge yüklemek için geçerli bir öğrenci numarası giriniz."
                    : $"'{ogrenciNo.Trim()}' öğrenci numarasına ait kayıt bulunamadı.";
                return RedirectToAction(nameof(Index));
            }
        }

        if (string.IsNullOrWhiteSpace(belgeTuru))
        {
            TempData["Hata"] = "Belge türü seçilmelidir.";
            return RedirectToAction(nameof(Index));
        }

        BelgeTalepleri? hedefTalep = null;
        if (talepId.HasValue)
        {
            hedefTalep = await _context.BelgeTalepleris
                .FirstOrDefaultAsync(t => t.TalepId == talepId.Value && t.OgrenciId == hedefOgrenci.OgrenciId);

            if (hedefTalep == null)
            {
                if (User.IsInRole("Ogrenci")) return Forbid();
                TempData["Hata"] = "Seçilen belge talebi bu öğrenciye ait değil veya bulunamadı.";
                return RedirectToAction(nameof(Index));
            }
        }

        var kayit = await _dosyaGuvenlik.InceleVeKaydetAsync(
            dosya,
            "Belgeler",
            $"{hedefOgrenci.OgrenciNo}_{belgeTuru}",
            gorselIzniVar: false);

        if (!kayit.Basarili)
        {
            TempData["Hata"] = kayit.Hata;
            if (User.IsInRole("Koordinator")) TempData["AcikOgrenciId"] = hedefOgrenci.OgrenciId;
            return RedirectToAction(nameof(Index));
        }

        string? temizDonem = string.IsNullOrWhiteSpace(donemAdi) ? null : donemAdi.Trim();

        var oncekiSurumler = await _context.Belgelers
            .Where(b => b.OgrenciId == hedefOgrenci.OgrenciId &&
                        b.BelgeTuru == belgeTuru &&
                        b.DonemAdi == temizDonem &&
                        b.TalepId == talepId)
            .ToListAsync();

        int yeniSurumNo = (oncekiSurumler.Any() ? oncekiSurumler.Max(x => x.SurumNo) : 0) + 1;
        foreach (var eski in oncekiSurumler.Where(x => x.AktifSurumMu))
        {
            eski.AktifSurumMu = false;
        }

        var simdi = DateTime.UtcNow.AddHours(3);
        var yeniBelge = new Belgeler
        {
            OgrenciId = hedefOgrenci.OgrenciId,
            TalepId = talepId,
            BelgeTuru = belgeTuru.Trim(),
            DonemAdi = temizDonem,
            SurumNo = yeniSurumNo,
            AktifSurumMu = true,
            DepolananDosyaAdi = kayit.DepolananDosyaAdi!,
            OrijinalDosyaAdi = kayit.OrijinalDosyaAdi!,
            IcerikTuru = kayit.IcerikTuru!,
            DosyaBoyutuByte = kayit.BoyutByte,
            Sha256Ozet = kayit.Sha256Ozet!,
            YukleyenKullanici = User.Identity?.Name ?? "Sistem",
            YukleyenRol = User.IsInRole("Koordinator") ? "Koordinator" : "Ogrenci",
            YuklemeTarihi = simdi,
            Aciklama = aciklama?.Trim()
        };

        _context.Belgelers.Add(yeniBelge);

        // Öğrenci istenen ek belgeyi yüklediğinde durumu "Yüklendi" yapılır (koordinatöre bildirim düşer)
        if (hedefTalep != null)
        {
            hedefTalep.Durum = User.IsInRole("Koordinator") ? "Görüldü" : "Yüklendi";
            hedefTalep.KarsilanmaTarihi = simdi;
        }

        await _context.SaveChangesAsync();

        await _audit.KaydetAsync(
            "Belgeler",
            yeniBelge.BelgeId,
            "BelgeYukle",
            yeniSurumNo > 1 ? new { OncekiSurum = yeniSurumNo - 1 } : null,
            new { yeniBelge.OgrenciId, yeniBelge.BelgeTuru, yeniBelge.DonemAdi, yeniBelge.SurumNo, yeniBelge.OrijinalDosyaAdi, yeniBelge.Sha256Ozet },
            aciklama?.Trim() ?? $"Belge v{yeniSurumNo} yüklendi");

        string belgeTurAdi = belgeTuru.Trim() switch
        {
            "DonemSonuTranskript" => "Güncel Transkript",
            "ProtokolFormu" => "Protokol Formu",
            "DersKayitFormu" => "Ders Kayıt Formu",
            "EkBelge" => "Ek Belge",
            _ => belgeTuru.Trim()
        };

        TempData["Basari"] = $"{belgeTurAdi} başarıyla yüklendi.";
        if (User.IsInRole("Koordinator")) TempData["AcikOgrenciId"] = hedefOgrenci.OgrenciId;
        return RedirectToAction(nameof(Index));
    }

    // POST: Belgeler/EkBelgeTalepEt (Koordinatör öğrenciden gerekçeli ek belge ister)
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Koordinator")]
    public async Task<IActionResult> EkBelgeTalepEt(int? ogrenciId, string? ogrenciNo, string baslik, string aciklama, DateTime? sonTeslimTarihi)
    {
        Ogrenciler? hedefOgrenci = null;

        if (!string.IsNullOrWhiteSpace(ogrenciNo))
        {
            string temizOgrNo = ogrenciNo.Trim();
            hedefOgrenci = await _context.Ogrencilers.FirstOrDefaultAsync(o => o.OgrenciNo == temizOgrNo);
        }
        else if (ogrenciId.HasValue)
        {
            hedefOgrenci = await _context.Ogrencilers.FindAsync(ogrenciId.Value);
        }

        if (hedefOgrenci == null)
        {
            TempData["Hata"] = string.IsNullOrWhiteSpace(ogrenciNo)
                ? "Ek belge talebi için öğrenci numarası zorunludur."
                : $"'{ogrenciNo.Trim()}' öğrenci numarasına ait kayıt bulunamadı.";
            return RedirectToAction(nameof(Index));
        }

        if (string.IsNullOrWhiteSpace(baslik) || string.IsNullOrWhiteSpace(aciklama))
        {
            TempData["Hata"] = "Ek belge talebi için başlık ve açıklama zorunludur.";
            TempData["AcikOgrenciId"] = hedefOgrenci.OgrenciId;
            return RedirectToAction(nameof(Index));
        }

        var talep = new BelgeTalepleri
        {
            OgrenciId = hedefOgrenci.OgrenciId,
            BelgeTuru = "EkBelge",
            Baslik = baslik.Trim(),
            Aciklama = aciklama.Trim(),
            SonTeslimTarihi = sonTeslimTarihi,
            Durum = "Bekliyor",
            TalepEdenKullanici = User.Identity?.Name ?? "Koordinator",
            OlusturmaTarihi = DateTime.UtcNow.AddHours(3)
        };

        _context.BelgeTalepleris.Add(talep);
        await _context.SaveChangesAsync();

        await _audit.KaydetAsync("BelgeTalepleri", talep.TalepId, "EkBelgeTalebi", null,
            new { talep.OgrenciId, talep.Baslik, talep.SonTeslimTarihi }, aciklama.Trim());

        TempData["Basari"] = $"{hedefOgrenci.OgrenciNo} numaralı öğrenci için ek belge talebi oluşturuldu.";
        TempData["AcikOgrenciId"] = hedefOgrenci.OgrenciId;
        return RedirectToAction(nameof(Index));
    }

    // POST: Belgeler/TalepGorulduIsaretle (Koordinatör yüklenen belge bildirimini okundu işaretler)
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Koordinator")]
    public async Task<IActionResult> TalepGorulduIsaretle(int talepId, bool acikTut = false)
    {
        var talep = await _context.BelgeTalepleris.FindAsync(talepId);
        if (talep == null) return NotFound();

        if (talep.Durum == "Yüklendi")
        {
            talep.Durum = "Görüldü";
            await _context.SaveChangesAsync();
        }

        if (acikTut)
        {
            TempData["AcikOgrenciId"] = talep.OgrenciId;
        }

        return RedirectToAction(nameof(Index));
    }

    // POST: Belgeler/TumTaleplerGorulduIsaretle (Tüm yeni belge bildirimlerini okundu işaretler)
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Roles = "Koordinator")]
    public async Task<IActionResult> TumTaleplerGorulduIsaretle()
    {
        var yeniTalepler = await _context.BelgeTalepleris
            .Where(t => t.Durum == "Yüklendi")
            .ToListAsync();

        if (yeniTalepler.Any())
        {
            foreach (var t in yeniTalepler)
            {
                t.Durum = "Görüldü";
            }
            await _context.SaveChangesAsync();
            TempData["Basari"] = $"{yeniTalepler.Count} yeni belge bildirimi okundu olarak işaretlendi.";
        }

        return RedirectToAction(nameof(Index));
    }

    // GET: Belgeler/Indir/5 (Yalnızca yetkili kişiler erişebilir — IDOR, Path Traversal & önbellek korumalı)
    [Authorize(Roles = "Koordinator,BolumBaskani,Ogrenci")]
    public async Task<IActionResult> Indir(int id)
    {
        var belge = await _context.Belgelers
            .Include(b => b.Ogrenci)
            .FirstOrDefaultAsync(b => b.BelgeId == id);

        if (belge == null) return NotFound();

        if (User.IsInRole("Ogrenci") && belge.Ogrenci?.OgrenciNo != User.Identity?.Name)
            return Forbid();

        string? tamYol = _dosyaGuvenlik.GuvenliDosyaYoluBul(belge.DepolananDosyaAdi, "Belgeler", "Evraklar");
        if (tamYol == null) return NotFound("Belge dosyası sunucu arşivinde bulunamadı.");

        string guvenliIcerikTuru = belge.IcerikTuru switch
        {
            "application/pdf" or "image/jpeg" or "image/png" => belge.IcerikTuru,
            _ => "application/octet-stream"
        };

        Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
        Response.Headers["Pragma"] = "no-cache";

        return PhysicalFile(tamYol, guvenliIcerikTuru, enableRangeProcessing: true);
    }
}