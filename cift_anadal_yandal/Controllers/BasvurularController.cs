using System;
using System.Collections.Generic;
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
    [Authorize]
    public class BasvurularController : Controller
    {
        private static readonly string[] GecerliBelgeTurleri =
        {
            "Transkript",
            "ProtokolFormu",
            "DersKayitFormu"
        };

        private readonly CiftAnadalYandalDbContext _context;
        private readonly IslemKaydiServisi _audit;
        private readonly YonergeKontrolServisi _yonergeKontrol;
        private readonly DosyaGuvenlikServisi _dosyaGuvenlik;

        public BasvurularController(
            CiftAnadalYandalDbContext context,
            IslemKaydiServisi audit,
            YonergeKontrolServisi yonergeKontrol,
            DosyaGuvenlikServisi dosyaGuvenlik)
        {
            _context = context;
            _audit = audit;
            _yonergeKontrol = yonergeKontrol;
            _dosyaGuvenlik = dosyaGuvenlik;
        }

        private void KaydedilenDosyalariTemizle(params string?[] dosyaAdlari)
        {
            foreach (var ad in dosyaAdlari)
            {
                if (string.IsNullOrWhiteSpace(ad)) continue;
                string? yol = _dosyaGuvenlik.GuvenliDosyaYoluBul(ad, "Evraklar");
                if (yol != null && System.IO.File.Exists(yol))
                {
                    try { System.IO.File.Delete(yol); } catch { /* temizlik hatasını yut */ }
                }
            }
        }

        // GET: Basvurular
        public async Task<IActionResult> Index()
        {
            var sorgu = _context.Basvurulars
                .Include(b => b.HedefBolum)
                .Include(b => b.Ogrenci)
                    .ThenInclude(o => o.AnaBolum)
                .AsQueryable();

            if (User.IsInRole("Ogrenci"))
            {
                var ogrenciNo = User.Identity?.Name;
                var ogrenci = await _context.Ogrencilers.FirstOrDefaultAsync(o => o.OgrenciNo == ogrenciNo);
                ViewBag.BasvuruAcikMi = ogrenci?.BasvuruAcikMi ?? false;

                sorgu = sorgu.Where(b => b.Ogrenci != null && b.Ogrenci.OgrenciNo == ogrenciNo);
            }

            return View(await sorgu.OrderByDescending(b => b.BasvuruTarihi).ToListAsync());
        }

        // GET: Basvurular/Details/5
        [Authorize(Roles = "Koordinator,BolumBaskani,Ogrenci")]
        public async Task<IActionResult> Details(int? id)
        {
            if (id == null) return NotFound();

            var basvuru = await _context.Basvurulars
                .Include(b => b.HedefBolum)
                .Include(b => b.Ogrenci)
                    .ThenInclude(o => o.AnaBolum)
                .FirstOrDefaultAsync(m => m.BasvuruId == id);

            if (basvuru == null) return NotFound();

            // IDOR Koruması
            if (User.IsInRole("Ogrenci") && basvuru.Ogrenci?.OgrenciNo != User.Identity?.Name)
            {
                return Forbid();
            }

            // Başvuru anında dondurulmuş yönerge kural kontrol sonuçlarını getir (yeni sürümle değişmez)
            ViewBag.KuralKontrolleri = await _context.BasvuruKuralKontrolleris
                .Where(k => k.BasvuruId == basvuru.BasvuruId)
                .OrderBy(k => k.KontrolId)
                .ToListAsync();

            return View(basvuru);
        }

        // YETKİLİ VE GÜVENLİ PDF GÖRÜNTÜLEME (IDOR + Path Traversal + Önbellek Korumalı)
        [Authorize(Roles = "Koordinator,BolumBaskani,Ogrenci")]
        public async Task<IActionResult> EvrakGoruntule(int basvuruId, string belgeTuru)
        {
            var basvuru = await _context.Basvurulars
                .Include(b => b.Ogrenci)
                .FirstOrDefaultAsync(b => b.BasvuruId == basvuruId);

            if (basvuru == null) return NotFound();

            if (User.IsInRole("Ogrenci") && basvuru.Ogrenci?.OgrenciNo != User.Identity?.Name)
            {
                return Forbid();
            }

            string? dosyaAdi = belgeTuru switch
            {
                "Transkript" => basvuru.TranskriptYolu,
                "ProtokolFormu" => basvuru.ProtokolFormuYolu,
                "DersKayitFormu" => basvuru.DersKayitFormuYolu,
                _ => null
            };

            if (string.IsNullOrEmpty(dosyaAdi)) return NotFound();

            Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
            Response.Headers["Pragma"] = "no-cache";

            string? guvenliYol = _dosyaGuvenlik.GuvenliDosyaYoluBul(dosyaAdi, "Evraklar");
            if (guvenliYol != null)
            {
                return PhysicalFile(guvenliYol, "application/pdf", enableRangeProcessing: true);
            }

            // Eski kayıtlara geriye dönük güvenli erişim
            string guvenliAd = Path.GetFileName(dosyaAdi);
            string eskiKlasor = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "evraklar"));
            string eskiYol = Path.GetFullPath(Path.Combine(eskiKlasor, guvenliAd));
            if (eskiYol.StartsWith(eskiKlasor + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                System.IO.File.Exists(eskiYol))
            {
                return PhysicalFile(eskiYol, "application/pdf", enableRangeProcessing: true);
            }

            return NotFound();
        }

        // GET: Basvurular/Create
        [Authorize(Roles = "Ogrenci")]
        public async Task<IActionResult> Create()
        {
            var ogrenciNo = User.Identity?.Name;
            var ogrenci = await _context.Ogrencilers
                .Include(o => o.AnaBolum)
                .FirstOrDefaultAsync(o => o.OgrenciNo == ogrenciNo && o.AktifMi);

            if (ogrenci == null)
            {
                return Content("Hata: Koordinatör tarafından tanımlanmış aktif öğrenci kaydınız bulunamadı!");
            }

            ViewBag.BasvuruAcikMi = ogrenci.BasvuruAcikMi;
            ViewBag.Ogrenci = ogrenci;
            return View();
        }

        // POST: Basvurular/Create — TÜM EVRAKLAR DosyaGuvenlikServisi İLE TARANIR VE YÖNERGE SONUÇLARI DONDURULUR
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Ogrenci")]
        public async Task<IActionResult> Create(IFormFile? transkriptDosyasi, IFormFile? protokolDosyasi, IFormFile? dersKayitDosyasi)
        {
            var ogrenciNo = User.Identity?.Name;
            var mevcutOgrenci = await _context.Ogrencilers
                .Include(o => o.AnaBolum)
                .FirstOrDefaultAsync(o => o.OgrenciNo == ogrenciNo && o.AktifMi);

            if (mevcutOgrenci == null) return Unauthorized();

            if (!mevcutOgrenci.BasvuruAcikMi)
            {
                TempData["BilgiMesaji"] = "Mevcut başvuru hakkınızı kullandınız. Yeni bir başvuru açılmadığı sürece tekrar başvuru yapamazsınız.";
                return RedirectToAction(nameof(Index));
            }

            var transkriptSonuc = await _dosyaGuvenlik.InceleVeKaydetAsync(
                transkriptDosyasi, "Evraklar", $"{mevcutOgrenci.OgrenciNo}_Transkript", gorselIzniVar: false);

            if (!transkriptSonuc.Basarili)
            {
                ViewBag.Hata = $"Transkript: {transkriptSonuc.Hata}";
                ViewBag.BasvuruAcikMi = mevcutOgrenci.BasvuruAcikMi;
                ViewBag.Ogrenci = mevcutOgrenci;
                return View();
            }

            var protokolSonuc = await _dosyaGuvenlik.InceleVeKaydetAsync(
                protokolDosyasi, "Evraklar", $"{mevcutOgrenci.OgrenciNo}_ProtokolFormu", gorselIzniVar: false);

            if (!protokolSonuc.Basarili)
            {
                KaydedilenDosyalariTemizle(transkriptSonuc.DepolananDosyaAdi);
                ViewBag.Hata = $"Protokol Formu: {protokolSonuc.Hata}";
                ViewBag.BasvuruAcikMi = mevcutOgrenci.BasvuruAcikMi;
                ViewBag.Ogrenci = mevcutOgrenci;
                return View();
            }

            var dersKayitSonuc = await _dosyaGuvenlik.InceleVeKaydetAsync(
                dersKayitDosyasi, "Evraklar", $"{mevcutOgrenci.OgrenciNo}_DersKayitFormu", gorselIzniVar: false);

            if (!dersKayitSonuc.Basarili)
            {
                KaydedilenDosyalariTemizle(transkriptSonuc.DepolananDosyaAdi, protokolSonuc.DepolananDosyaAdi);
                ViewBag.Hata = $"Ders Kayıt Formu: {dersKayitSonuc.Hata}";
                ViewBag.BasvuruAcikMi = mevcutOgrenci.BasvuruAcikMi;
                ViewBag.Ogrenci = mevcutOgrenci;
                return View();
            }

            var pcBolum = await _context.Bolumlers.FirstOrDefaultAsync(b => b.BolumAdi.Contains("Bilgisayar"));
            var simdi = DateTime.UtcNow.AddHours(3);

            var yeniBasvuru = new Basvurular
            {
                OgrenciId = mevcutOgrenci.OgrenciId,
                HedefBolumId = pcBolum?.BolumId,
                BasvuruTuru = mevcutOgrenci.BasvuruTuru ?? "Çift Anadal",
                BasvuruTarihi = simdi,
                Durum = "Onay Bekliyor",
                KilitliMi = false,
                GeriyeDonukMu = false,
                TranskriptYolu = transkriptSonuc.DepolananDosyaAdi,
                ProtokolFormuYolu = protokolSonuc.DepolananDosyaAdi,
                DersKayitFormuYolu = dersKayitSonuc.DepolananDosyaAdi,
                SonGuncellemeTarihi = simdi
            };

            mevcutOgrenci.BasvuruAcikMi = false;

            _context.Basvurulars.Add(yeniBasvuru);
            await _context.SaveChangesAsync();

            // O günkü aktif yönerge sürümüyle denetle ve kontrol sonuçlarını kalıcı olarak dondur
            try
            {
                await _yonergeKontrol.BasvuruyuDenetleVeKaydetAsync(yeniBasvuru, mevcutOgrenci);
            }
            catch (InvalidOperationException ex)
            {
                TempData["BilgiMesaji"] = $"Başvurunuz alındı ancak otomatik yönerge denetimi yapılamadı: {ex.Message}";
            }

            await _audit.KaydetAsync(
                "Basvurular",
                yeniBasvuru.BasvuruId,
                "Ekleme",
                null,
                new
                {
                    yeniBasvuru.OgrenciId,
                    yeniBasvuru.BasvuruTuru,
                    yeniBasvuru.Durum,
                    yeniBasvuru.KuralSurumId,
                    TranskriptSha256 = transkriptSonuc.Sha256Ozet,
                    ProtokolSha256 = protokolSonuc.Sha256Ozet,
                    DersKayitSha256 = dersKayitSonuc.Sha256Ozet
                },
                "Öğrenci yeni başvuru oluşturdu");

            return RedirectToAction(nameof(Index));
        }

        // POST: Basvurular/Onayla/5 -> ONAYLANDI VE KİLİTLİ
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> Onayla(int id, string? gerekce)
        {
            var basvuru = await _context.Basvurulars.FindAsync(id);
            if (basvuru == null) return NotFound();

            if (basvuru.KilitliMi || (basvuru.Durum != "Beklemede" && basvuru.Durum != "Onay Bekliyor"))
            {
                TempData["Hata"] = "Bu başvuru zaten sonuçlandırılmış ve kilitlenmiştir.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var eski = new { basvuru.Durum, basvuru.KilitliMi, basvuru.Gerekce };

            basvuru.Durum = "Onaylandı ve Kilitli";
            basvuru.KilitliMi = true;
            basvuru.Gerekce = gerekce?.Trim();
            basvuru.SonGuncellemeTarihi = DateTime.UtcNow.AddHours(3);

            await _context.SaveChangesAsync();

            await _audit.KaydetAsync(
                "Basvurular",
                basvuru.BasvuruId,
                "Onay",
                eski,
                new { basvuru.Durum, basvuru.KilitliMi, basvuru.Gerekce },
                string.IsNullOrWhiteSpace(gerekce) ? "Koordinatör başvuruyu onayladı ve kilitledi" : gerekce.Trim());

            TempData["Basari"] = "Başvuru onaylandı ve kilitlendi.";
            return RedirectToAction(nameof(Index));
        }

        // POST: Basvurular/Reddet/5 -> GEREKÇELİ RET VE KİLİT
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> Reddet(int id, string? gerekce)
        {
            var basvuru = await _context.Basvurulars.FindAsync(id);
            if (basvuru == null) return NotFound();

            if (basvuru.KilitliMi || (basvuru.Durum != "Beklemede" && basvuru.Durum != "Onay Bekliyor"))
            {
                TempData["Hata"] = "Bu başvuru zaten sonuçlandırılmış ve kilitlenmiştir.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (string.IsNullOrWhiteSpace(gerekce))
            {
                TempData["Hata"] = "Başvuruyu reddetmek için gerekçe yazmak zorunludur.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var eski = new { basvuru.Durum, basvuru.KilitliMi, basvuru.Gerekce };

            basvuru.Durum = "Reddedildi";
            basvuru.KilitliMi = true;
            basvuru.Gerekce = gerekce.Trim();
            basvuru.SonGuncellemeTarihi = DateTime.UtcNow.AddHours(3);

            await _context.SaveChangesAsync();

            await _audit.KaydetAsync(
                "Basvurular",
                basvuru.BasvuruId,
                "Ret",
                eski,
                new { basvuru.Durum, basvuru.KilitliMi, basvuru.Gerekce },
                gerekce.Trim());

            TempData["Basari"] = "Başvuru gerekçeli olarak reddedildi ve kilitlendi.";
            return RedirectToAction(nameof(Index));
        }

        // POST: Basvurular/DuzeltmeIste/5 -> GEREKÇELİ DÜZELTME (Eski kayıt silinmez, öğrenciye yeniden hak açılır)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> DuzeltmeIste(int id, string gerekce)
        {
            var basvuru = await _context.Basvurulars
                .Include(b => b.Ogrenci)
                .FirstOrDefaultAsync(b => b.BasvuruId == id);

            if (basvuru == null) return NotFound();

            if (basvuru.KilitliMi)
            {
                TempData["Hata"] = "Kilitli bir başvuru için düzeltme istenemez.";
                return RedirectToAction(nameof(Details), new { id });
            }

            if (string.IsNullOrWhiteSpace(gerekce))
            {
                TempData["Hata"] = "Düzeltme istemek için gerekçe yazmak zorunludur.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var eski = new { basvuru.Durum, basvuru.KilitliMi, basvuru.Gerekce, OgrenciBasvuruAcikMi = basvuru.Ogrenci?.BasvuruAcikMi };

            basvuru.Durum = "Düzeltme İstendi";
            basvuru.KilitliMi = true; // Bu deneme kilitlenir, öğrenci yeni deneme olarak gönderir
            basvuru.Gerekce = gerekce.Trim();
            basvuru.SonGuncellemeTarihi = DateTime.UtcNow.AddHours(3);

            if (basvuru.Ogrenci != null)
            {
                basvuru.Ogrenci.BasvuruAcikMi = true;
            }

            await _context.SaveChangesAsync();

            await _audit.KaydetAsync(
                "Basvurular",
                basvuru.BasvuruId,
                "Duzeltme",
                eski,
                new { basvuru.Durum, basvuru.KilitliMi, basvuru.Gerekce, OgrenciBasvuruAcikMi = basvuru.Ogrenci?.BasvuruAcikMi },
                gerekce.Trim());

            TempData["Basari"] = "Düzeltme talebi kaydedildi; öğrencinin yeni başvuru denemesi yapabilmesi için hakkı açıldı.";
            return RedirectToAction(nameof(Index));
        }

        // POST: Basvurular/IptalEt/5 -> GEREKÇELİ İPTAL (KAYIT SİLİNMEZ!)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> IptalEt(int id, string gerekce)
        {
            var basvuru = await _context.Basvurulars.FindAsync(id);
            if (basvuru == null) return NotFound();

            if (string.IsNullOrWhiteSpace(gerekce))
            {
                TempData["Hata"] = "Başvuruyu iptal etmek için gerekçe yazmak zorunludur.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var eski = new { basvuru.Durum, basvuru.KilitliMi, basvuru.Gerekce };

            basvuru.Durum = "İptal Edildi";
            basvuru.KilitliMi = true;
            basvuru.Gerekce = gerekce.Trim();
            basvuru.SonGuncellemeTarihi = DateTime.UtcNow.AddHours(3);

            await _context.SaveChangesAsync();

            await _audit.KaydetAsync(
                "Basvurular",
                basvuru.BasvuruId,
                "Iptal",
                eski,
                new { basvuru.Durum, basvuru.KilitliMi, basvuru.Gerekce },
                gerekce.Trim());

            TempData["Basari"] = "Başvuru silinmeden 'İptal Edildi' olarak kilitlendi.";
            return RedirectToAction(nameof(Index));
        }

        // POST: Basvurular/EvrakGuncelle (Belge türü izin listeli, DosyaGuvenlikServisi taramalı, Audit Log'lu)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> EvrakGuncelle(int basvuruId, string belgeTuru, IFormFile? yeniDosya, string? gerekce, string? returnUrl)
        {
            var basvuru = await _context.Basvurulars
                .Include(b => b.Ogrenci)
                .FirstOrDefaultAsync(b => b.BasvuruId == basvuruId);

            if (basvuru == null) return NotFound();

            if (!GecerliBelgeTurleri.Contains(belgeTuru))
            {
                TempData["Hata"] = "Geçersiz belge türü seçildi.";
            }
            else
            {
                string ogrenciNo = basvuru.Ogrenci?.OgrenciNo ?? "Ogrenci";
                var kayit = await _dosyaGuvenlik.InceleVeKaydetAsync(
                    yeniDosya,
                    "Evraklar",
                    $"{ogrenciNo}_{belgeTuru}",
                    gorselIzniVar: false);

                if (!kayit.Basarili)
                {
                    TempData["Hata"] = kayit.Hata;
                }
                else
                {
                    string yeniDosyaAdi = kayit.DepolananDosyaAdi!;
                    string? eskiDosyaAdi = null;

                    if (belgeTuru == "Transkript") { eskiDosyaAdi = basvuru.TranskriptYolu; basvuru.TranskriptYolu = yeniDosyaAdi; }
                    else if (belgeTuru == "ProtokolFormu") { eskiDosyaAdi = basvuru.ProtokolFormuYolu; basvuru.ProtokolFormuYolu = yeniDosyaAdi; }
                    else if (belgeTuru == "DersKayitFormu") { eskiDosyaAdi = basvuru.DersKayitFormuYolu; basvuru.DersKayitFormuYolu = yeniDosyaAdi; }

                    basvuru.SonGuncellemeTarihi = DateTime.UtcNow.AddHours(3);
                    await _context.SaveChangesAsync();

                    await _audit.KaydetAsync(
                        "Basvurular",
                        basvuru.BasvuruId,
                        "EvrakGuncelle",
                        new { BelgeTuru = belgeTuru, EskiDosya = eskiDosyaAdi },
                        new { BelgeTuru = belgeTuru, YeniDosya = yeniDosyaAdi, Sha256 = kayit.Sha256Ozet },
                        string.IsNullOrWhiteSpace(gerekce) ? "Koordinatör kayıt evrağını güncelledi" : gerekce.Trim());

                    TempData["Basari"] = "Kayıt evrağı başarıyla güncellendi ve işlem kaydına alındı.";
                }
            }

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
            {
                TempData["AcikOgrenciId"] = basvuru.OgrenciId;
                return Redirect(returnUrl);
            }

            return RedirectToAction(nameof(Details), new { id = basvuruId });
        }

        // NOT: Hiçbir başvuru kaydı fiziksel olarak silinemeyeceği için Delete / DeleteConfirmed aksiyonları kaldırılmıştır.
    }
}