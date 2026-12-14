using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using cift_anadal_yandal.Models;
using cift_anadal_yandal.Services;

namespace cift_anadal_yandal.Controllers
{
    [Authorize(Roles = "Koordinator")]
    public class OgrencilerController : Controller
    {
        private static readonly string[] GecerliBasvuruTurleri = { "Çift Anadal", "Yandal" };

        private readonly CiftAnadalYandalDbContext _context;
        private readonly IslemKaydiServisi _audit;

        public OgrencilerController(CiftAnadalYandalDbContext context, IslemKaydiServisi audit)
        {
            _context = context;
            _audit = audit;
        }

        // Hem virgüllü (3,3) hem noktalı (3.3) GANO girişini güvenli biçimde ayrıştırır ve 0-4 aralığını denetler
        private static bool GnoAyristir(string? hamDeger, bool zorunlu, out decimal? sonuc, out string hata)
        {
            sonuc = null;
            hata = "";

            if (string.IsNullOrWhiteSpace(hamDeger))
            {
                if (zorunlu)
                {
                    hata = "GANO alanı zorunludur.";
                    return false;
                }
                return true;
            }

            string temiz = hamDeger.Trim();
            if (!Regex.IsMatch(temiz, @"^\d+([.,]\d+)?$"))
            {
                hata = "Geçerli bir sayısal GANO giriniz (Örn: 3,30 veya 3.30).";
                return false;
            }

            if (!decimal.TryParse(temiz.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal deger))
            {
                hata = "Geçerli bir sayısal GANO giriniz (Örn: 3,30 veya 3.30).";
                return false;
            }

            if (deger < 0m || deger > 4m)
            {
                hata = "GANO değeri 0,00 ile 4,00 arasında olmalıdır.";
                return false;
            }

            sonuc = Math.Round(deger, 2, MidpointRounding.AwayFromZero);
            return true;
        }

        // GET: Ogrenciler
        public async Task<IActionResult> Index()
        {
            var ogrenciler = await _context.Ogrencilers
                .Include(o => o.AnaBolum)
                .OrderByDescending(o => o.AktifMi)
                .ThenByDescending(o => o.OgrenciId)
                .ToListAsync();

            return View(ogrenciler);
        }

        // GET: Ogrenciler/Details/5
        public async Task<IActionResult> Details(int? id)
        {
            if (id == null) return NotFound();

            var ogrenci = await _context.Ogrencilers
                .Include(o => o.AnaBolum)
                .FirstOrDefaultAsync(m => m.OgrenciId == id);

            if (ogrenci == null) return NotFound();

            return View(ogrenci);
        }

        // GET: Ogrenciler/Create
        public IActionResult Create()
        {
            ViewData["AnaBolumId"] = new SelectList(_context.Bolumlers, "BolumId", "BolumAdi");
            return View();
        }

        // POST: Ogrenciler/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Ogrenciler ogrenciler, string OgrenciSifre)
        {
            ogrenciler.OgrenciNo = ogrenciler.OgrenciNo?.Trim() ?? "";
            ogrenciler.Ad = ogrenciler.Ad?.Trim() ?? "";
            ogrenciler.Soyad = ogrenciler.Soyad?.Trim() ?? "";
            ogrenciler.BasvuruTuru = ogrenciler.BasvuruTuru?.Trim() ?? "";
            OgrenciSifre = OgrenciSifre?.Trim() ?? "";

            // Virgül/nokta ayracı kaynaklı yanlış bağlamayı (3,3 -> 33) önlemek için ham form değerini oku
            ModelState.Remove(nameof(Ogrenciler.GenelNotOrtalamasi));
            string? hamGno = Request.Form[nameof(Ogrenciler.GenelNotOrtalamasi)].FirstOrDefault();
            if (GnoAyristir(hamGno, zorunlu: true, out decimal? gnoDegeri, out string gnoHata))
            {
                ogrenciler.GenelNotOrtalamasi = gnoDegeri!.Value;
            }
            else
            {
                ModelState.AddModelError(nameof(Ogrenciler.GenelNotOrtalamasi), gnoHata);
            }

            if (!GirisDogrulama.OgrenciNoGecerliMi(ogrenciler.OgrenciNo, out string noHata))
            {
                ModelState.AddModelError("OgrenciNo", noHata);
            }

            if (!GirisDogrulama.SifreGecerliMi(OgrenciSifre, out string sifreHata, ogrenciler.OgrenciNo))
            {
                ModelState.AddModelError("OgrenciSifre", sifreHata);
            }

            if (!GecerliBasvuruTurleri.Contains(ogrenciler.BasvuruTuru))
            {
                ModelState.AddModelError(nameof(Ogrenciler.BasvuruTuru), "Geçersiz başvuru türü seçildi.");
            }

            if (ogrenciler.MevcutYariyil < 1 || ogrenciler.MevcutYariyil > 12)
            {
                ModelState.AddModelError(nameof(Ogrenciler.MevcutYariyil), "Mevcut yarıyıl 1 ile 12 arasında olmalıdır.");
            }

            if (ogrenciler.ProgramSuresiYil < 2 || ogrenciler.ProgramSuresiYil > 6)
            {
                ModelState.AddModelError(nameof(Ogrenciler.ProgramSuresiYil), "Program süresi 2 ile 6 yıl arasında olmalıdır.");
            }

            bool bolumVarMi = ogrenciler.AnaBolumId.HasValue &&
                              await _context.Bolumlers.AnyAsync(b => b.BolumId == ogrenciler.AnaBolumId.Value);
            if (!bolumVarMi)
            {
                ModelState.AddModelError(nameof(Ogrenciler.AnaBolumId), "Geçerli bir ana bölüm seçiniz.");
            }

            bool numaraVarMi = await _context.Ogrencilers.AnyAsync(o => o.OgrenciNo == ogrenciler.OgrenciNo);
            if (numaraVarMi)
            {
                ModelState.AddModelError("OgrenciNo", "Bu öğrenci numarası sistemde zaten kayıtlı.");
            }

            bool kullaniciVarMi = await _context.Kullanicilars.AnyAsync(k => k.KullaniciAdi == ogrenciler.OgrenciNo);
            if (kullaniciVarMi)
            {
                ModelState.AddModelError("OgrenciNo", "Bu öğrenci numarası ile sistemde zaten bir kullanıcı hesabı bulunuyor.");
            }

            if (ModelState.IsValid)
            {
                // Overposting (Mass Assignment) koruması: yalnızca izinli alanlar atanır
                var yeniOgrenci = new Ogrenciler
                {
                    OgrenciNo = ogrenciler.OgrenciNo,
                    Ad = ogrenciler.Ad,
                    Soyad = ogrenciler.Soyad,
                    GenelNotOrtalamasi = ogrenciler.GenelNotOrtalamasi,
                    AnaBolumId = ogrenciler.AnaBolumId,
                    BasvuruTuru = ogrenciler.BasvuruTuru,
                    MevcutYariyil = ogrenciler.MevcutYariyil,
                    ProgramSuresiYil = ogrenciler.ProgramSuresiYil,
                    ProgramDurumu = "Aktif",
                    BasvuruAcikMi = true,
                    AktifMi = true,
                    GeriyeDonukKayitMi = false,
                    GnoAltinaDusmeSayisi = 0,
                    UstUsteDersAlmamaDonemSayisi = 0,
                    KayitTarihi = DateTime.UtcNow.AddHours(3)
                };

                _context.Ogrencilers.Add(yeniOgrenci);

                var hasher = new PasswordHasher<Kullanicilar>();
                var yeniKullanici = new Kullanicilar
                {
                    KullaniciAdi = yeniOgrenci.OgrenciNo,
                    Rol = "Ogrenci"
                };
                yeniKullanici.Sifre = hasher.HashPassword(yeniKullanici, OgrenciSifre);
                _context.Kullanicilars.Add(yeniKullanici);

                await _context.SaveChangesAsync();

                await _audit.KaydetAsync(
                    "Ogrenciler",
                    yeniOgrenci.OgrenciId,
                    "Ekleme",
                    null,
                    new
                    {
                        yeniOgrenci.OgrenciNo,
                        yeniOgrenci.Ad,
                        yeniOgrenci.Soyad,
                        yeniOgrenci.GenelNotOrtalamasi,
                        yeniOgrenci.AnaBolumId,
                        yeniOgrenci.BasvuruTuru,
                        yeniOgrenci.MevcutYariyil,
                        yeniOgrenci.ProgramSuresiYil,
                        yeniOgrenci.ProgramDurumu,
                        yeniOgrenci.BasvuruAcikMi,
                        yeniOgrenci.AktifMi
                    },
                    "Koordinatör yeni öğrenci tanımladı");

                TempData["Basari"] = $"{yeniOgrenci.OgrenciNo} numaralı öğrenci eklendi.";
                return RedirectToAction(nameof(Index));
            }

            ViewData["AnaBolumId"] = new SelectList(_context.Bolumlers, "BolumId", "BolumAdi", ogrenciler.AnaBolumId);
            return View(ogrenciler);
        }

        // GET: Ogrenciler/Edit/5
        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null) return NotFound();

            var ogrenci = await _context.Ogrencilers.FindAsync(id);
            if (ogrenci == null) return NotFound();

            ViewData["AnaBolumId"] = new SelectList(_context.Bolumlers, "BolumId", "BolumAdi", ogrenci.AnaBolumId);
            return View(ogrenci);
        }

        // POST: Ogrenciler/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, Ogrenciler formOgrenci, string? gerekce)
        {
            if (id != formOgrenci.OgrenciId) return NotFound();

            var mevcut = await _context.Ogrencilers.FindAsync(id);
            if (mevcut == null) return NotFound();

            formOgrenci.OgrenciNo = formOgrenci.OgrenciNo?.Trim() ?? "";
            formOgrenci.Ad = formOgrenci.Ad?.Trim() ?? "";
            formOgrenci.Soyad = formOgrenci.Soyad?.Trim() ?? "";
            formOgrenci.BasvuruTuru = formOgrenci.BasvuruTuru?.Trim() ?? "";
            gerekce = gerekce?.Trim();

            // Formdan kaldırılan alanların ModelState doğrulamasını etkilememesi için temizle
            ModelState.Remove(nameof(Ogrenciler.ProgramSuresiYil));
            ModelState.Remove(nameof(Ogrenciler.YandalGno));

            // Ana Dal GANO (virgül/nokta normalize)
            ModelState.Remove(nameof(Ogrenciler.GenelNotOrtalamasi));
            string? hamGno = Request.Form[nameof(Ogrenciler.GenelNotOrtalamasi)].FirstOrDefault();
            if (GnoAyristir(hamGno, zorunlu: true, out decimal? gnoDegeri, out string gnoHata))
            {
                formOgrenci.GenelNotOrtalamasi = gnoDegeri!.Value;
            }
            else
            {
                ModelState.AddModelError(nameof(Ogrenciler.GenelNotOrtalamasi), gnoHata);
            }

            if (string.IsNullOrWhiteSpace(gerekce))
            {
                ModelState.AddModelError("gerekce", "Öğrenci bilgilerini güncellemek için işlem gerekçesi girmek zorunludur.");
            }

            if (!GirisDogrulama.OgrenciNoGecerliMi(formOgrenci.OgrenciNo, out string noHata))
            {
                ModelState.AddModelError("OgrenciNo", noHata);
            }

            if (!GecerliBasvuruTurleri.Contains(formOgrenci.BasvuruTuru))
            {
                ModelState.AddModelError(nameof(Ogrenciler.BasvuruTuru), "Geçersiz başvuru türü seçildi.");
            }

            if (formOgrenci.MevcutYariyil < 1 || formOgrenci.MevcutYariyil > 12)
            {
                ModelState.AddModelError(nameof(Ogrenciler.MevcutYariyil), "Mevcut yarıyıl 1 ile 12 arasında olmalıdır.");
            }

            bool bolumVarMi = formOgrenci.AnaBolumId.HasValue &&
                              await _context.Bolumlers.AnyAsync(b => b.BolumId == formOgrenci.AnaBolumId.Value);
            if (!bolumVarMi)
            {
                ModelState.AddModelError(nameof(Ogrenciler.AnaBolumId), "Geçerli bir ana bölüm seçiniz.");
            }

            bool numaraBaskasindaVar = await _context.Ogrencilers
                .AnyAsync(o => o.OgrenciNo == formOgrenci.OgrenciNo && o.OgrenciId != id);

            if (numaraBaskasindaVar)
            {
                ModelState.AddModelError("OgrenciNo", "Bu öğrenci numarası sistemde başka bir öğrenciye kayıtlı.");
            }

            if (mevcut.OgrenciNo != formOgrenci.OgrenciNo)
            {
                bool yeniHesapCakismasi = await _context.Kullanicilars
                    .AnyAsync(k => k.KullaniciAdi == formOgrenci.OgrenciNo);
                if (yeniHesapCakismasi)
                {
                    ModelState.AddModelError("OgrenciNo", "Bu öğrenci numarası sistemde başka bir kullanıcı hesabına ait.");
                }
            }

            if (ModelState.IsValid)
            {
                var eski = new
                {
                    mevcut.OgrenciNo,
                    mevcut.Ad,
                    mevcut.Soyad,
                    mevcut.GenelNotOrtalamasi,
                    mevcut.AnaBolumId,
                    mevcut.BasvuruTuru,
                    mevcut.MevcutYariyil,
                    mevcut.GnoAltinaDusmeSayisi,
                    mevcut.UstUsteDersAlmamaDonemSayisi
                };

                // Öğrenci numarası değiştiyse giriş hesabındaki kullanıcı adını da güncelle
                if (mevcut.OgrenciNo != formOgrenci.OgrenciNo)
                {
                    var kullanici = await _context.Kullanicilars
                        .FirstOrDefaultAsync(k => k.KullaniciAdi == mevcut.OgrenciNo && k.Rol == "Ogrenci");
                    if (kullanici != null)
                    {
                        kullanici.KullaniciAdi = formOgrenci.OgrenciNo;
                    }
                }

                mevcut.OgrenciNo = formOgrenci.OgrenciNo;
                mevcut.Ad = formOgrenci.Ad;
                mevcut.Soyad = formOgrenci.Soyad;
                mevcut.GenelNotOrtalamasi = formOgrenci.GenelNotOrtalamasi;
                mevcut.AnaBolumId = formOgrenci.AnaBolumId;
                mevcut.BasvuruTuru = formOgrenci.BasvuruTuru;
                mevcut.MevcutYariyil = formOgrenci.MevcutYariyil;
                mevcut.GnoAltinaDusmeSayisi = Math.Clamp(formOgrenci.GnoAltinaDusmeSayisi, 0, 10);
                mevcut.UstUsteDersAlmamaDonemSayisi = Math.Clamp(formOgrenci.UstUsteDersAlmamaDonemSayisi, 0, 10);

                await _context.SaveChangesAsync();

                var yeni = new
                {
                    mevcut.OgrenciNo,
                    mevcut.Ad,
                    mevcut.Soyad,
                    mevcut.GenelNotOrtalamasi,
                    mevcut.AnaBolumId,
                    mevcut.BasvuruTuru,
                    mevcut.MevcutYariyil,
                    mevcut.GnoAltinaDusmeSayisi,
                    mevcut.UstUsteDersAlmamaDonemSayisi
                };

                await _audit.KaydetAsync(
                    "Ogrenciler",
                    mevcut.OgrenciId,
                    "Guncelleme",
                    eski,
                    yeni,
                    gerekce!);

                TempData["Basari"] = "Öğrenci bilgileri güncellendi ve işlem kaydına alındı.";
                return RedirectToAction(nameof(Index));
            }

            formOgrenci.ProgramDurumu = mevcut.ProgramDurumu;
            ViewBag.Gerekce = gerekce;
            ViewData["AnaBolumId"] = new SelectList(_context.Bolumlers, "BolumId", "BolumAdi", formOgrenci.AnaBolumId);
            return View(formOgrenci);
        }

        // POST: Ogrenciler/KayitDondur
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> KayitDondur(int id, string? gerekce)
        {
            var ogrenci = await _context.Ogrencilers.FindAsync(id);
            if (ogrenci == null) return NotFound();

            if (!ogrenci.AktifMi)
            {
                TempData["Hata"] = "Pasif durumdaki öğrencinin kaydı dondurulamaz.";
                return RedirectToAction(nameof(Index));
            }

            string mevcutDurum = string.IsNullOrWhiteSpace(ogrenci.ProgramDurumu) ? "Aktif" : ogrenci.ProgramDurumu;
            if (mevcutDurum != "Aktif")
            {
                TempData["Hata"] = $"{ogrenci.OgrenciNo} numaralı öğrencinin mevcut durumu '{mevcutDurum}' olduğu için kayıt dondurulamaz.";
                return RedirectToAction(nameof(Index));
            }

            var eski = new { ogrenci.OgrenciNo, ProgramDurumu = mevcutDurum };

            ogrenci.ProgramDurumu = "Kayıt Donduruldu";
            await _context.SaveChangesAsync();

            string temizGerekce = string.IsNullOrWhiteSpace(gerekce)
                ? "Koordinatör tarafından öğrencinin kaydı donduruldu"
                : gerekce.Trim();

            await _audit.KaydetAsync(
                "Ogrenciler",
                ogrenci.OgrenciId,
                "KayitDondur",
                eski,
                new { ogrenci.OgrenciNo, ogrenci.ProgramDurumu },
                temizGerekce);

            TempData["Basari"] = $"{ogrenci.OgrenciNo} - {ogrenci.Ad} {ogrenci.Soyad} öğrencisinin kaydı donduruldu. Artık ders kaydı yapamaz.";
            return RedirectToAction(nameof(Index));
        }

        // POST: Ogrenciler/KayitDondurmaKaldir
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> KayitDondurmaKaldir(int id, string? gerekce)
        {
            var ogrenci = await _context.Ogrencilers.FindAsync(id);
            if (ogrenci == null) return NotFound();

            if (ogrenci.ProgramDurumu != "Kayıt Donduruldu")
            {
                TempData["Hata"] = $"{ogrenci.OgrenciNo} numaralı öğrencinin kaydı dondurulmuş durumda değil.";
                return RedirectToAction(nameof(Index));
            }

            var eski = new { ogrenci.OgrenciNo, ogrenci.ProgramDurumu };

            ogrenci.ProgramDurumu = "Aktif";
            await _context.SaveChangesAsync();

            string temizGerekce = string.IsNullOrWhiteSpace(gerekce)
                ? "Koordinatör tarafından öğrencinin kayıt dondurma işlemi kaldırıldı"
                : gerekce.Trim();

            await _audit.KaydetAsync(
                "Ogrenciler",
                ogrenci.OgrenciId,
                "KayitAktiflestir",
                eski,
                new { ogrenci.OgrenciNo, ogrenci.ProgramDurumu },
                temizGerekce);

            TempData["Basari"] = $"{ogrenci.OgrenciNo} - {ogrenci.Ad} {ogrenci.Soyad} öğrencisinin kaydı yeniden aktifleştirildi.";
            return RedirectToAction(nameof(Index));
        }

        // POST: Ogrenciler/PasifeAl/5 (Hiçbir öğrenci kaydı fiziksel olarak silinmez!)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PasifeAl(int id, string gerekce)
        {
            var ogrenci = await _context.Ogrencilers.FindAsync(id);
            if (ogrenci == null) return NotFound();

            if (string.IsNullOrWhiteSpace(gerekce))
            {
                TempData["Hata"] = "Öğrenci kaydını pasife almak için gerekçe girmek zorunludur.";
                return RedirectToAction(nameof(Index));
            }

            var eski = new { ogrenci.AktifMi, ogrenci.BasvuruAcikMi };

            ogrenci.AktifMi = false;
            ogrenci.BasvuruAcikMi = false;
            await _context.SaveChangesAsync();

            var yeni = new { ogrenci.AktifMi, ogrenci.BasvuruAcikMi };
            await _audit.KaydetAsync("Ogrenciler", ogrenci.OgrenciId, "PasifeAl", eski, yeni, gerekce.Trim());

            TempData["Basari"] = $"{ogrenci.OgrenciNo} numaralı öğrenci silinmeden pasife alındı.";
            return RedirectToAction(nameof(Index));
        }

        // POST: Ogrenciler/AktifeAl/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AktifeAl(int id, string gerekce)
        {
            var ogrenci = await _context.Ogrencilers.FindAsync(id);
            if (ogrenci == null) return NotFound();

            if (string.IsNullOrWhiteSpace(gerekce))
            {
                TempData["Hata"] = "Öğrenciyi tekrar aktife almak için gerekçe girmek zorunludur.";
                return RedirectToAction(nameof(Index));
            }

            var eski = new { ogrenci.AktifMi };

            ogrenci.AktifMi = true;
            await _context.SaveChangesAsync();

            var yeni = new { ogrenci.AktifMi };
            await _audit.KaydetAsync("Ogrenciler", ogrenci.OgrenciId, "AktifeAl", eski, yeni, gerekce.Trim());

            TempData["Basari"] = $"{ogrenci.OgrenciNo} numaralı öğrenci tekrar aktife alındı.";
            return RedirectToAction(nameof(Index));
        }

        // NOT: Hiçbir öğrenci kaydı fiziksel olarak silinemeyeceği için Delete / DeleteConfirmed aksiyonları kaldırılmıştır.
    }
}