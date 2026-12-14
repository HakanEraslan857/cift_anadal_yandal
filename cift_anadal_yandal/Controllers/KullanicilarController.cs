using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using cift_anadal_yandal.Models;
using cift_anadal_yandal.Services;

namespace cift_anadal_yandal.Controllers
{
    public class KullanicilarController : Controller
    {
        private static readonly string[] GecerliRoller = { "Ogrenci", "Koordinator", "BolumBaskani" };

        private readonly CiftAnadalYandalDbContext _context;
        private readonly IslemKaydiServisi _audit;

        public KullanicilarController(CiftAnadalYandalDbContext context, IslemKaydiServisi audit)
        {
            _context = context;
            _audit = audit;
        }

        // GET: Kullanicilar/Login
        public IActionResult Login()
        {
            if (User.Identity != null && User.Identity.IsAuthenticated)
            {
                return RedirectToAction("Index", "Basvurular");
            }

            return View();
        }

        // POST: Giriş İşlemini Yap
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("LoginLimiti")]
        public async Task<IActionResult> Login(string kullaniciAdi, string sifre, string rol)
        {
            const string genelHata = "Kullanıcı adı, şifre veya seçilen rol hatalı!";

            kullaniciAdi = kullaniciAdi?.Trim() ?? "";
            rol = rol?.Trim() ?? "";

            // 1. ÖN KONTROL: Veritabanı ve PasswordHasher'a gitmeden uzunluk (DoS), rol ve karakter kontrolü
            if (!GecerliRoller.Contains(rol) ||
                kullaniciAdi.Length > 50 ||
                !GirisDogrulama.SadeceHarfVeRakamMi(kullaniciAdi) ||
                !GirisDogrulama.SifreLoginOnKontrolGecerliMi(sifre))
            {
                ViewBag.Hata = genelHata;
                return View();
            }

            var kullanici = await _context.Kullanicilars
                .FirstOrDefaultAsync(k => k.KullaniciAdi == kullaniciAdi && k.Rol == rol);

            bool sifreDogruMu = false;

            if (kullanici != null)
            {
                var hasher = new PasswordHasher<Kullanicilar>();

                if (kullanici.Sifre != null && kullanici.Sifre.StartsWith("AQAAAA"))
                {
                    var sonuc = hasher.VerifyHashedPassword(kullanici, kullanici.Sifre, sifre);
                    if (sonuc == PasswordVerificationResult.Success)
                    {
                        sifreDogruMu = true;
                    }
                    else if (sonuc == PasswordVerificationResult.SuccessRehashNeeded)
                    {
                        sifreDogruMu = true;
                        kullanici.Sifre = hasher.HashPassword(kullanici, sifre);
                        await _context.SaveChangesAsync();
                    }
                }
                else if (kullanici.Sifre == sifre)
                {
                    sifreDogruMu = true;
                    kullanici.Sifre = hasher.HashPassword(kullanici, sifre);
                    await _context.SaveChangesAsync();
                }
            }

            if (kullanici != null && sifreDogruMu)
            {
                var claims = new List<Claim>
                {
                    new Claim(ClaimTypes.Name, kullanici.KullaniciAdi),
                    new Claim(ClaimTypes.Role, kullanici.Rol)
                };

                var claimsIdentity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
                await HttpContext.SignInAsync(
                    CookieAuthenticationDefaults.AuthenticationScheme,
                    new ClaimsPrincipal(claimsIdentity));

                return RedirectToAction("Index", "Basvurular");
            }

            ViewBag.Hata = genelHata;
            return View();
        }

        // GET: Kullanicilar/SifreYonetimi (Koordinatör tüm rollerin şifresini değiştirebilir)
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> SifreYonetimi()
        {
            var kullanicilar = await _context.Kullanicilars
                .AsNoTracking()
                .ToListAsync();

            var sirali = kullanicilar
                .OrderBy(k => k.Rol == "Koordinator" ? 0 : k.Rol == "BolumBaskani" ? 1 : 2)
                .ThenBy(k => k.KullaniciAdi)
                .ToList();

            var ogrenciAdlari = await _context.Ogrencilers
                .AsNoTracking()
                .ToDictionaryAsync(o => o.OgrenciNo, o => $"{o.Ad} {o.Soyad}");

            ViewBag.OgrenciAdlari = ogrenciAdlari;
            return View(sirali);
        }

        // POST: Kullanicilar/SifreDegistir
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> SifreDegistir(
            string kullaniciAdi,
            string rol,
            string yeniSifre,
            string yeniSifreTekrar,
            string? gerekce)
        {
            if (string.IsNullOrWhiteSpace(kullaniciAdi) || string.IsNullOrWhiteSpace(rol))
            {
                TempData["Hata"] = "Geçersiz kullanıcı seçimi.";
                return RedirectToAction(nameof(SifreYonetimi));
            }

            if (yeniSifre != yeniSifreTekrar)
            {
                TempData["Hata"] = "Girilen yeni şifreler birbiriyle eşleşmiyor.";
                return RedirectToAction(nameof(SifreYonetimi));
            }

            if (!GirisDogrulama.SifreGecerliMi(yeniSifre, out string sifreHata, kullaniciAdi))
            {
                TempData["Hata"] = sifreHata;
                return RedirectToAction(nameof(SifreYonetimi));
            }

            var kullanici = await _context.Kullanicilars
                .FirstOrDefaultAsync(k => k.KullaniciAdi == kullaniciAdi && k.Rol == rol);

            if (kullanici == null)
            {
                TempData["Hata"] = "Kullanıcı kaydı bulunamadı.";
                return RedirectToAction(nameof(SifreYonetimi));
            }

            var hasher = new PasswordHasher<Kullanicilar>();
            kullanici.Sifre = hasher.HashPassword(kullanici, yeniSifre);
            await _context.SaveChangesAsync();

            // Güvenlik gereği düz metin şifre loga ASLA yazılmaz
            await _audit.KaydetAsync(
                "Kullanicilar",
                kullanici.KullaniciAdi,
                "SifreDegistir",
                new { kullanici.KullaniciAdi, kullanici.Rol, Sifre = "***" },
                new { kullanici.KullaniciAdi, kullanici.Rol, Sifre = "*** (Güncellendi)" },
                string.IsNullOrWhiteSpace(gerekce) ? "Koordinatör kullanıcı şifresini güncelledi" : gerekce.Trim());

            TempData["Basari"] = $"'{kullanici.KullaniciAdi}' ({kullanici.Rol}) hesabının şifresi başarıyla güncellendi.";
            return RedirectToAction(nameof(SifreYonetimi));
        }

        // Çıkış Yapma İşlemi (Logout CSRF korumalı)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction("Login", "Kullanicilar");
        }

        // Yetkisiz Erişim Ekranı
        public IActionResult AccessDenied()
        {
            return View();
        }
    }
}