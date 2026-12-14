using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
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
    public class DersSecimiController : Controller
    {
        private static readonly string[] GecerliAkademikDurumlar =
        {
            "Devam Ediyor",
            "Başarılı",
            "Başarısız",
            "Muaf"
        };

        private readonly CiftAnadalYandalDbContext _context;
        private readonly IslemKaydiServisi _audit;
        private readonly DosyaGuvenlikServisi _dosyaGuvenlik;

        public DersSecimiController(
            CiftAnadalYandalDbContext context,
            IslemKaydiServisi audit,
            DosyaGuvenlikServisi dosyaGuvenlik)
        {
            _context = context;
            _audit = audit;
            _dosyaGuvenlik = dosyaGuvenlik;
        }

        // YARDIMCI: Tarih kısıtı olmadan şu an açık olan ders kayıt oturumunu getirir
        private async Task<DersKayitDonemleri?> AcikDersKaydiniGetirAsync()
        {
            return await _context.DersKayitDonemleris
                .Where(d => d.AktifMi)
                .OrderByDescending(d => d.OlusturmaTarihi)
                .FirstOrDefaultAsync();
        }

        // YARDIMCI: Tarih/dönem kısıtı olmadan açık transkript zorunluluğunu getirir
        private async Task<DonemSonuTranskriptDonemleri?> AcikTranskriptZorunlulugunuGetirAsync()
        {
            return await _context.DonemSonuTranskriptDonemleris
                .Where(d => d.AktifMi)
                .OrderByDescending(d => d.OlusturmaTarihi)
                .FirstOrDefaultAsync();
        }

        // YARDIMCI: Kayıt anına göre akademik dönem etiketini otomatik üretir
        private static string GuncelDonemEtiketi(DateTime tarih)
        {
            if (tarih.Month >= 9)
                return $"{tarih.Year}-{tarih.Year + 1} Güz";
            if (tarih.Month == 1)
                return $"{tarih.Year - 1}-{tarih.Year} Güz";
            return $"{tarih.Year - 1}-{tarih.Year} Bahar";
        }

        // YARDIMCI: CSV'den gelen akademik durum metnini Türkçe harf farklarına dayanıklı biçimde çözer
        private static string? CsvAkademikDurumCoz(string? hamDurum)
        {
            if (string.IsNullOrWhiteSpace(hamDurum)) return "Devam Ediyor";

            string temiz = hamDurum.Trim()
                .Replace("İ", "i").Replace("I", "i").Replace("ı", "i")
                .Replace("Ş", "s").Replace("ş", "s")
                .Replace("Ğ", "g").Replace("ğ", "g")
                .Replace("Ü", "u").Replace("ü", "u")
                .Replace("Ö", "o").Replace("ö", "o")
                .Replace("Ç", "c").Replace("ç", "c")
                .ToLowerInvariant();

            return temiz switch
            {
                "devam ediyor" or "devam" => "Devam Ediyor",
                "basarili" => "Başarılı",
                "muaf" => "Muaf",
                "basarisiz" => "Başarısız",
                _ => null
            };
        }

        // YARDIMCI: Öğrencinin programına ve ana bölümüne uygun aktif protokolü getirir
        private async Task<Protokoller?> AktifProtokoluGetirAsync(Ogrenciler ogrenci)
        {
            var programTuru = ogrenci.BasvuruTuru ?? "Çift Anadal";

            var protokol = await _context.Protokollers
                .Include(p => p.Yuvalar.Where(y => y.AktifMi))
                    .ThenInclude(y => y.Ders)
                .FirstOrDefaultAsync(p => p.AktifMi &&
                                          p.ProgramTuru == programTuru &&
                                          p.KaynakBolumId == ogrenci.AnaBolumId);

            if (protokol == null)
            {
                protokol = await _context.Protokollers
                    .Include(p => p.Yuvalar.Where(y => y.AktifMi))
                        .ThenInclude(y => y.Ders)
                    .FirstOrDefaultAsync(p => p.AktifMi && p.ProgramTuru == programTuru);
            }

            return protokol;
        }

        // YARDIMCI: Tamamlanan, Muaf, Devam Eden ve Kalan Ders/AKTS Özetini Hesaplar
        private async Task<OgrenciDersOzet> OzetHesaplaAsync(Ogrenciler ogrenci, List<OgrenciDersSecimleri> secimler, Protokoller? protokol)
        {
            int hedefAkts = protokol?.HedefAkts ?? 0;
            int hedefDersSayisi = protokol?.Yuvalar.Count(y => y.AktifMi) ?? 0;

            if (hedefAkts == 0)
            {
                var aktifSurum = await _context.YonergeKuralSurumleris
                    .Include(s => s.Kurallar)
                    .FirstOrDefaultAsync(s => s.ProgramTuru == (ogrenci.BasvuruTuru ?? "Çift Anadal") && s.AktifMi);

                if (aktifSurum != null)
                {
                    var minAktsKural = aktifSurum.Kurallar.FirstOrDefault(k => k.KuralKodu == "MIN_SECIM_AKTS" || k.KuralKodu == "PROGRAM_TOPLAM_AKTS_LISANS");
                    var minDersKural = aktifSurum.Kurallar.FirstOrDefault(k => k.KuralKodu == "MIN_SECIM_DERS_SAYISI");
                    if (minAktsKural != null) hedefAkts = (int)minAktsKural.SayisalDeger;
                    if (minDersKural != null) hedefDersSayisi = (int)minDersKural.SayisalDeger;
                }
            }

            var gecerliKayitlar = secimler
                .Where(s => s.Durum != "İptal Edildi" && s.Durum != "Reddedildi" && s.AkademikDurum != "İptal")
                .GroupBy(s => s.YuvaId.HasValue ? $"Y_{s.YuvaId}" : $"D_{s.DersId}")
                .Select(g => g.OrderByDescending(x => x.DenemeNo).ThenByDescending(x => x.SecimId).First())
                .ToList();

            int tamamlananAkts = gecerliKayitlar
                .Where(x => x.AkademikDurum == "Başarılı")
                .Sum(x => x.Yuva?.GerekliAkts ?? x.Ders?.Akts ?? 0);

            int muafAkts = gecerliKayitlar
                .Where(x => x.AkademikDurum == "Muaf")
                .Sum(x => x.Yuva?.GerekliAkts ?? x.Ders?.Akts ?? 0);

            int devamEdenAkts = gecerliKayitlar
                .Where(x => x.AkademikDurum == "Devam Ediyor")
                .Sum(x => x.Yuva?.GerekliAkts ?? x.Ders?.Akts ?? 0);

            int tamamlananDers = gecerliKayitlar.Count(x => x.AkademikDurum == "Başarılı" || x.AkademikDurum == "Muaf");
            int kalanAkts = Math.Max(0, hedefAkts - (tamamlananAkts + muafAkts));
            int kalanDers = Math.Max(0, hedefDersSayisi - tamamlananDers);

            return new OgrenciDersOzet
            {
                HedefAkts = hedefAkts,
                TamamlananAkts = tamamlananAkts,
                MuafAkts = muafAkts,
                DevamEdenAkts = devamEdenAkts,
                KalanAkts = kalanAkts,
                HedefDersSayisi = hedefDersSayisi,
                TamamlananDersSayisi = tamamlananDers,
                KalanDersSayisi = kalanDers
            };
        }

        // ÖĞRENCİ DERS SEÇİM VE PROTOKOL TAKİP EKRANI
        [Authorize(Roles = "Ogrenci")]
        public async Task<IActionResult> Index()
        {
            var ogrenciNo = User.Identity?.Name;
            var ogrenci = await _context.Ogrencilers
                .Include(o => o.AnaBolum)
                .FirstOrDefaultAsync(o => o.OgrenciNo == ogrenciNo && o.AktifMi);

            if (ogrenci == null) return Unauthorized();

            var onayliBasvuru = await _context.Basvurulars
                .FirstOrDefaultAsync(b => b.OgrenciId == ogrenci.OgrenciId &&
                                         (b.Durum == "Onaylandı" || b.Durum == "Kabul Edildi" || b.Durum == "Onaylandı ve Kilitli"));

            ViewBag.BasvuruOnayliMi = (onayliBasvuru != null);
            ViewBag.Ogrenci = ogrenci;

            if (onayliBasvuru == null)
            {
                return View(new List<Dersler>());
            }

            var protokol = await AktifProtokoluGetirAsync(ogrenci);
            var mevcutSecimler = await _context.OgrenciDersSecimleris
                .Include(s => s.Ders)
                .Include(s => s.Yuva)
                .Where(s => s.OgrenciId == ogrenci.OgrenciId)
                .OrderByDescending(s => s.SecimTarihi)
                .ThenByDescending(s => s.DenemeNo)
                .ToListAsync();

            var aktifKayit = await AcikDersKaydiniGetirAsync();
            bool programAktifMi = string.IsNullOrWhiteSpace(ogrenci.ProgramDurumu) || ogrenci.ProgramDurumu == "Aktif";
            bool dersKaydiAcikMi = (aktifKayit != null && programAktifMi);

            OgrenciDersSecimleri? sonSecim = aktifKayit != null
                ? mevcutSecimler.FirstOrDefault(s =>
                    !s.GeriyeDonukMu &&
                    s.SecimTarihi.HasValue &&
                    s.SecimTarihi.Value >= aktifKayit.OlusturmaTarihi)
                : mevcutSecimler.FirstOrDefault();

            var ozet = await OzetHesaplaAsync(ogrenci, mevcutSecimler, protokol);

            ViewBag.Protokol = protokol;
            ViewBag.MevcutSecimler = mevcutSecimler;
            ViewBag.SecimDurumu = sonSecim?.Durum;
            ViewBag.SecimGerekcesi = sonSecim?.Gerekce;
            ViewBag.DersOzet = ozet;
            ViewBag.AktifKayit = aktifKayit;
            ViewBag.DersKaydiAcikMi = dersKaydiAcikMi;

            var aktifDersler = await _context.Derslers
                .Where(d => d.AktifMi)
                .OrderBy(d => d.Yariyil)
                .ThenBy(d => d.DersId)
                .ToListAsync();

            return View(aktifDersler);
        }

        // ÖĞRENCİ DERS SEÇİMİNİ KAYDETME (POST)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Ogrenci")]
        public async Task<IActionResult> Kaydet(List<int> secilenDersIds, Dictionary<int, int>? yuvaEslesmeleri)
        {
            var ogrenciNo = User.Identity?.Name;
            var ogrenci = await _context.Ogrencilers.FirstOrDefaultAsync(o => o.OgrenciNo == ogrenciNo && o.AktifMi);
            if (ogrenci == null) return Unauthorized();

            var onayliBasvuru = await _context.Basvurulars
                .FirstOrDefaultAsync(b => b.OgrenciId == ogrenci.OgrenciId &&
                                         (b.Durum == "Onaylandı" || b.Durum == "Kabul Edildi" || b.Durum == "Onaylandı ve Kilitli"));
            if (onayliBasvuru == null) return Unauthorized();

            bool programAktifMi = string.IsNullOrWhiteSpace(ogrenci.ProgramDurumu) || ogrenci.ProgramDurumu == "Aktif";
            if (!programAktifMi)
            {
                TempData["Hata"] = $"Program durumunuz '{ogrenci.ProgramDurumu}' olduğu için yeni ders kaydı yapamazsınız.";
                return RedirectToAction(nameof(Index));
            }

            var aktifKayit = await AcikDersKaydiniGetirAsync();
            if (aktifKayit == null)
            {
                TempData["Hata"] = "Ders kayıtları şu anda kapalıdır. Koordinatör ders kayıtlarını açtığında ders seçimi yapabilirsiniz.";
                return RedirectToAction(nameof(Index));
            }

            // Onay bekleyen kilitsiz kayıt zaten varsa ikinci kez göndermesini engelle
            bool bekleyenVarMi = await _context.OgrenciDersSecimleris
                .AnyAsync(s => s.OgrenciId == ogrenci.OgrenciId &&
                              (s.Durum == "Koordinatör Onayı Bekliyor" || s.Durum == "Onay Bekliyor"));

            if (bekleyenVarMi)
            {
                TempData["Hata"] = "Halihazırda koordinatör onayı bekleyen ders seçiminiz bulunmaktadır.";
                return RedirectToAction(nameof(Index));
            }

            var protokol = await AktifProtokoluGetirAsync(ogrenci);
            var eskiSecimler = await _context.OgrenciDersSecimleris
                .Where(s => s.OgrenciId == ogrenci.OgrenciId)
                .ToListAsync();

            // Bu açık kayıt oturumunda onaylanıp kilitlenmiş seçimi varsa tekrar göndermesini engelle
            bool buOturumOnayliVarMi = eskiSecimler.Any(s =>
                !s.GeriyeDonukMu &&
                s.SecimTarihi.HasValue &&
                s.SecimTarihi.Value >= aktifKayit.OlusturmaTarihi &&
                (s.Durum == "Onaylandı ve Kilitli" || s.Durum == "Onaylandı"));

            if (buOturumOnayliVarMi)
            {
                TempData["Hata"] = "Bu ders kayıt sürecindeki ders seçiminiz onaylanıp kilitlenmiştir. Değişiklik için koordinatörünüzle iletişime geçiniz.";
                return RedirectToAction(nameof(Index));
            }

            // İstemciden gelen DersId ve YuvaId değerlerini sunucu tarafında aktif katalog ve öğrenci protokolüyle doğrula
            var aktifDersIdSeti = await _context.Derslers
                .Where(d => d.AktifMi)
                .Select(d => d.DersId)
                .ToHashSetAsync();

            var gecerliYuvaIdSeti = protokol?.Yuvalar
                .Where(y => y.AktifMi)
                .Select(y => y.YuvaId)
                .ToHashSet() ?? new HashSet<int>();

            var eklenecekler = new List<(int DersId, int? YuvaId)>();
            if (yuvaEslesmeleri != null && yuvaEslesmeleri.Any())
            {
                foreach (var kvp in yuvaEslesmeleri.Where(x => x.Value > 0))
                {
                    if (!aktifDersIdSeti.Contains(kvp.Value)) continue;
                    int? guvenliYuvaId = gecerliYuvaIdSeti.Contains(kvp.Key) ? kvp.Key : null;
                    if (!eklenecekler.Any(x => x.DersId == kvp.Value))
                    {
                        eklenecekler.Add((kvp.Value, guvenliYuvaId));
                    }
                }
            }

            if (secilenDersIds != null && secilenDersIds.Any())
            {
                foreach (var dersId in secilenDersIds.Distinct())
                {
                    if (!aktifDersIdSeti.Contains(dersId)) continue;
                    if (!eklenecekler.Any(x => x.DersId == dersId))
                    {
                        eklenecekler.Add((dersId, null));
                    }
                }
            }

            if (!eklenecekler.Any())
            {
                TempData["Hata"] = "Lütfen katalogda aktif olan en az bir ders seçiniz!";
                return RedirectToAction(nameof(Index));
            }

            var simdi = DateTime.UtcNow.AddHours(3);
            string donemEtiketi = GuncelDonemEtiketi(simdi);
            var yeniKayitlar = new List<OgrenciDersSecimleri>();

            foreach (var item in eklenecekler)
            {
                bool zatenGecildi = eskiSecimler.Any(s =>
                    s.DersId == item.DersId &&
                    s.Durum != "İptal Edildi" &&
                    s.Durum != "Reddedildi" &&
                    s.Durum != "Düzeltme İstendi" &&
                    (s.AkademikDurum == "Başarılı" || s.AkademikDurum == "Muaf" || s.AkademikDurum == "Devam Ediyor"));

                if (zatenGecildi) continue;

                int maxDeneme = eskiSecimler
                    .Where(s => s.DersId == item.DersId)
                    .Select(s => (int?)s.DenemeNo)
                    .Max() ?? 0;

                int? eslesenYuvaId = item.YuvaId ?? protokol?.Yuvalar.FirstOrDefault(y => y.AktifMi && y.DersId == item.DersId)?.YuvaId;

                var yeni = new OgrenciDersSecimleri
                {
                    OgrenciId = ogrenci.OgrenciId,
                    ProtokolId = protokol?.ProtokolId,
                    YuvaId = eslesenYuvaId,
                    DersId = item.DersId,
                    DenemeNo = maxDeneme + 1,
                    DonemAdi = donemEtiketi,
                    SecimTarihi = simdi,
                    Durum = "Onay Bekliyor",
                    AkademikDurum = "Devam Ediyor",
                    KilitliMi = false,
                    GeriyeDonukMu = false,
                    IslemYapan = ogrenci.OgrenciNo,
                    SonGuncellemeTarihi = simdi
                };

                yeniKayitlar.Add(yeni);
                _context.OgrenciDersSecimleris.Add(yeni);
            }

            if (!yeniKayitlar.Any())
            {
                TempData["Hata"] = "Seçtiğiniz dersler zaten listenizde aktif, başarılı veya muaf durumdadır.";
                return RedirectToAction(nameof(Index));
            }

            var duzeltmeBekleyenler = eskiSecimler
                .Where(s => s.Durum == "Düzeltme İstendi" && !s.KilitliMi)
                .ToList();

            foreach (var eskiDuzeltme in duzeltmeBekleyenler)
            {
                eskiDuzeltme.KilitliMi = true;
                eskiDuzeltme.AkademikDurum = "İptal";
                eskiDuzeltme.SonGuncellemeTarihi = simdi;
            }

            await _context.SaveChangesAsync();

            await _audit.KaydetAsync(
                "OgrenciDersSecimleri",
                ogrenci.OgrenciId,
                "Ekleme",
                null,
                yeniKayitlar.Select(x => new { x.SecimId, x.DersId, x.YuvaId, x.DenemeNo, x.DonemAdi, x.Durum }).ToList(),
                duzeltmeBekleyenler.Any()
                    ? "Öğrenci düzeltilmiş ders seçimini yeniden gönderdi"
                    : "Öğrenci ders seçimi gönderdi");

            TempData["Basari"] = $"{yeniKayitlar.Count} ders koordinatör onayına gönderildi.";
            return RedirectToAction(nameof(Index));
        }

        // KOORDİNATÖR VE BÖLÜM BAŞKANI İÇİN DERS SEÇİM ONAY LİSTESİ (YENİDEN ESKİYE SIRALI)
        [Authorize(Roles = "Koordinator,BolumBaskani")]
        public async Task<IActionResult> OnayListesi()
        {
            var secimler = await _context.OgrenciDersSecimleris
                .Include(s => s.Ogrenci)
                    .ThenInclude(o => o.AnaBolum)
                .Include(s => s.Ders)
                .Include(s => s.Yuva)
                .OrderByDescending(s => s.SecimTarihi)
                .ThenByDescending(s => s.DenemeNo)
                .ToListAsync();

            var gruplanmis = secimler
                .Where(s => s.Ogrenci != null)
                .GroupBy(s => s.Ogrenci!)
                .OrderByDescending(g => g.Max(x => x.SecimTarihi))
                .ToList();

            var ogrenciOzetleri = new Dictionary<int, OgrenciDersOzet>();
            foreach (var grup in gruplanmis)
            {
                var protokol = await AktifProtokoluGetirAsync(grup.Key);
                ogrenciOzetleri[grup.Key.OgrenciId] = await OzetHesaplaAsync(grup.Key, grup.ToList(), protokol);
            }

            ViewBag.AktifKayit = await AcikDersKaydiniGetirAsync();
            ViewBag.AktifTranskript = await AcikTranskriptZorunlulugunuGetirAsync();
            ViewBag.OgrenciOzetleri = ogrenciOzetleri;
            ViewBag.TumDersler = await _context.Derslers.Where(d => d.AktifMi).OrderBy(d => d.Yariyil).ThenBy(d => d.DersId).ToListAsync();

            return View(gruplanmis);
        }

        // KOORDİNATÖR: TÜM AKTİF ÖĞRENCİLER İÇİN DERS KAYITLARINI AÇ
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> DersKaydiAc(string? aciklama)
        {
            var simdi = DateTime.UtcNow.AddHours(3);

            var oncekiAktifler = await _context.DersKayitDonemleris
                .Where(d => d.AktifMi)
                .ToListAsync();

            foreach (var eski in oncekiAktifler)
            {
                eski.AktifMi = false;
                eski.KapatmaTarihi = simdi;
            }

            var yeniKayit = new DersKayitDonemleri
            {
                DonemAdi = $"Ders Kaydı ({simdi:dd.MM.yyyy HH:mm})",
                BaslangicTarihi = simdi,
                BitisTarihi = simdi.AddYears(10),
                AktifMi = true,
                Aciklama = string.IsNullOrWhiteSpace(aciklama) ? null : aciklama.Trim(),
                OlusturanKullanici = User.Identity?.Name ?? "Koordinator",
                OlusturmaTarihi = simdi
            };

            _context.DersKayitDonemleris.Add(yeniKayit);
            await _context.SaveChangesAsync();

            var aktifOnayliSayisi = await _context.Basvurulars
                .Where(b => b.Durum == "Onaylandı" || b.Durum == "Kabul Edildi" || b.Durum == "Onaylandı ve Kilitli")
                .Join(_context.Ogrencilers.Where(o => o.AktifMi && (o.ProgramDurumu == null || o.ProgramDurumu == "" || o.ProgramDurumu == "Aktif")),
                      b => b.OgrenciId,
                      o => o.OgrenciId,
                      (b, o) => o.OgrenciId)
                .Distinct()
                .CountAsync();

            await _audit.KaydetAsync(
                "DersKayitDonemleri",
                yeniKayit.DonemId,
                "DersKaydiAc",
                null,
                new
                {
                    Durum = "Açık",
                    AcilisTarihi = simdi.ToString("dd.MM.yyyy HH:mm"),
                    AktifOgrenciSayisi = aktifOnayliSayisi,
                    yeniKayit.Aciklama
                },
                yeniKayit.Aciklama ?? "Tüm aktif öğrenciler için ders kayıtları açıldı");

            TempData["Basari"] = $"Ders kayıtları tüm aktif öğrenciler için açıldı ({aktifOnayliSayisi} aktif öğrenci kapsamdadır).";
            return RedirectToAction(nameof(OnayListesi));
        }

        // KOORDİNATÖR: DERS KAYITLARINI KAPAT
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> DersKaydiKapat(int? donemId, string? gerekce)
        {
            var aktifler = await _context.DersKayitDonemleris
                .Where(d => d.AktifMi)
                .ToListAsync();

            if (!aktifler.Any())
            {
                TempData["Hata"] = "Ders kayıtları zaten kapalıdır.";
                return RedirectToAction(nameof(OnayListesi));
            }

            var simdi = DateTime.UtcNow.AddHours(3);
            foreach (var d in aktifler)
            {
                d.AktifMi = false;
                d.KapatmaTarihi = simdi;
            }

            await _context.SaveChangesAsync();

            await _audit.KaydetAsync(
                "DersKayitDonemleri",
                donemId ?? aktifler.First().DonemId,
                "DersKaydiKapat",
                new { Durum = "Açık" },
                new { Durum = "Kapalı", KapatmaTarihi = simdi.ToString("dd.MM.yyyy HH:mm") },
                string.IsNullOrWhiteSpace(gerekce) ? "Ders kayıtları koordinatör tarafından kapatıldı" : gerekce.Trim());

            TempData["Basari"] = "Ders kayıtları tüm öğrenciler için kapatıldı.";
            return RedirectToAction(nameof(OnayListesi));
        }

        // KOORDİNATÖR: TÜM ÖĞRENCİLER İÇİN TRANSKRİPT ZORUNLULUĞUNU AÇ
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> TranskriptZorunluluguAc(string? aciklama)
        {
            var simdi = DateTime.UtcNow.AddHours(3);

            var oncekiAktifler = await _context.DonemSonuTranskriptDonemleris
                .Where(d => d.AktifMi)
                .ToListAsync();

            foreach (var eski in oncekiAktifler)
            {
                eski.AktifMi = false;
            }

            var yeniKayit = new DonemSonuTranskriptDonemleri
            {
                DonemAdi = $"Transkript ({simdi:dd.MM.yyyy HH:mm:ss})",
                SonTeslimTarihi = simdi.AddYears(10),
                AktifMi = true,
                Aciklama = string.IsNullOrWhiteSpace(aciklama) ? null : aciklama.Trim(),
                OlusturanKullanici = User.Identity?.Name ?? "Koordinator",
                OlusturmaTarihi = simdi
            };

            _context.DonemSonuTranskriptDonemleris.Add(yeniKayit);
            await _context.SaveChangesAsync();

            await _audit.KaydetAsync(
                "DonemSonuTranskriptDonemleri",
                yeniKayit.DonemId,
                "TranskriptZorunluluguAc",
                null,
                new { Durum = "Açık", AcilisTarihi = simdi.ToString("dd.MM.yyyy HH:mm"), yeniKayit.Aciklama },
                yeniKayit.Aciklama ?? "Tüm öğrenciler için transkript yükleme zorunluluğu açıldı");

            TempData["Basari"] = "Transkript yükleme zorunluluğu tüm öğrenciler için açıldı.";
            return RedirectToAction(nameof(OnayListesi));
        }

        // KOORDİNATÖR: TRANSKRİPT ZORUNLULUĞUNU KAPAT
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> TranskriptZorunluluguKapat(int? donemId, string? gerekce)
        {
            var aktifler = await _context.DonemSonuTranskriptDonemleris
                .Where(d => d.AktifMi)
                .ToListAsync();

            if (!aktifler.Any())
            {
                TempData["Hata"] = "Transkript yükleme zorunluluğu zaten kapalıdır.";
                return RedirectToAction(nameof(OnayListesi));
            }

            var simdi = DateTime.UtcNow.AddHours(3);
            foreach (var d in aktifler)
            {
                d.AktifMi = false;
            }

            await _context.SaveChangesAsync();

            await _audit.KaydetAsync(
                "DonemSonuTranskriptDonemleri",
                donemId ?? aktifler.First().DonemId,
                "TranskriptZorunluluguKapat",
                new { Durum = "Açık" },
                new { Durum = "Kapalı", KapatmaTarihi = simdi.ToString("dd.MM.yyyy HH:mm") },
                string.IsNullOrWhiteSpace(gerekce) ? "Transkript yükleme zorunluluğu koordinatör tarafından kapatıldı" : gerekce.Trim());

            TempData["Basari"] = "Transkript yükleme zorunluluğu tüm öğrenciler için kapatıldı.";
            return RedirectToAction(nameof(OnayListesi));
        }

        // KOORDİNATÖR: TEKİL DERS / MUAFİYET / GERİYE DÖNÜK DERS EKLEME
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> KoordinatorDersEkle(
            int ogrenciId,
            int? yuvaId,
            int dersId,
            string? akademikDurum,
            string? muafiyetKanitNotu,
            bool geriyeDonukMu = false)
        {
            TempData["AcikOgrenciId"] = ogrenciId;

            var ogrenci = await _context.Ogrencilers.FindAsync(ogrenciId);
            if (ogrenci == null) return NotFound();

            bool dersGecerliMi = await _context.Derslers.AnyAsync(d => d.DersId == dersId && d.AktifMi);
            if (!dersGecerliMi)
            {
                TempData["Hata"] = "Seçilen ders katalogda bulunamadı veya aktif değil.";
                return RedirectToAction(nameof(OnayListesi));
            }

            string temizAkademikDurum = string.IsNullOrWhiteSpace(akademikDurum) ? "Devam Ediyor" : akademikDurum.Trim();
            if (!GecerliAkademikDurumlar.Contains(temizAkademikDurum))
            {
                TempData["Hata"] = "Geçersiz akademik durum seçildi.";
                return RedirectToAction(nameof(OnayListesi));
            }

            bool aktifDersVar = await _context.OgrenciDersSecimleris.AnyAsync(s =>
                s.OgrenciId == ogrenciId &&
                s.DersId == dersId &&
                s.Durum != "İptal Edildi" &&
                s.Durum != "Reddedildi" &&
                s.AkademikDurum != "Başarısız" &&
                s.AkademikDurum != "İptal");

            if (aktifDersVar)
            {
                TempData["Hata"] = "Bu ders öğrencinin listesinde zaten aktif, başarılı veya muaf durumdadır.";
                return RedirectToAction(nameof(OnayListesi));
            }

            int sonDeneme = await _context.OgrenciDersSecimleris
                .Where(s => s.OgrenciId == ogrenciId && s.DersId == dersId)
                .Select(s => (int?)s.DenemeNo)
                .MaxAsync() ?? 0;

            var protokol = await AktifProtokoluGetirAsync(ogrenci);
            int? eslesenYuvaId = (yuvaId.HasValue && protokol?.Yuvalar.Any(y => y.AktifMi && y.YuvaId == yuvaId.Value) == true)
                ? yuvaId
                : protokol?.Yuvalar.FirstOrDefault(y => y.AktifMi && y.DersId == dersId)?.YuvaId;

            var simdi = DateTime.UtcNow.AddHours(3);

            var yeniSecim = new OgrenciDersSecimleri
            {
                OgrenciId = ogrenciId,
                ProtokolId = protokol?.ProtokolId,
                YuvaId = eslesenYuvaId,
                DersId = dersId,
                DenemeNo = sonDeneme + 1,
                DonemAdi = GuncelDonemEtiketi(simdi),
                SecimTarihi = simdi,
                Durum = "Onaylandı ve Kilitli",
                AkademikDurum = temizAkademikDurum,
                MuafiyetKanitNotu = string.IsNullOrWhiteSpace(muafiyetKanitNotu) ? null : muafiyetKanitNotu.Trim(),
                Gerekce = null,
                KilitliMi = true,
                GeriyeDonukMu = geriyeDonukMu,
                IslemYapan = User.Identity?.Name,
                SonGuncellemeTarihi = simdi
            };

            _context.OgrenciDersSecimleris.Add(yeniSecim);
            await _context.SaveChangesAsync();

            await _audit.KaydetAsync(
                "OgrenciDersSecimleri",
                yeniSecim.SecimId,
                geriyeDonukMu ? "GeriyeDonuk" : "DersEkle",
                null,
                new { yeniSecim.OgrenciId, yeniSecim.YuvaId, yeniSecim.DersId, yeniSecim.DenemeNo, yeniSecim.AkademikDurum, yeniSecim.MuafiyetKanitNotu, yeniSecim.Durum },
                geriyeDonukMu ? "Koordinatör geriye dönük ders ekledi" : "Koordinatör öğrenciye ders ekledi");

            TempData["Basari"] = "Ders eklendi ve kayıt altına alındı.";
            return RedirectToAction(nameof(OnayListesi));
        }

        // KOORDİNATÖR: ÖĞRENCİYE CSV İLE TOPLU DERS / MUAFİYET AKTARIMI
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> KoordinatorDersCsvYukle(int ogrenciId, IFormFile? csvDosya)
        {
            TempData["AcikOgrenciId"] = ogrenciId;

            var ogrenci = await _context.Ogrencilers.FindAsync(ogrenciId);
            if (ogrenci == null) return NotFound();

            // Boyut (2 MB), satır üst sınırı (1000), satır uzunluğu ve ikili dosya (binary) kontrolü
            var csvSonuc = await _dosyaGuvenlik.CsvInceleVeSatirlariOkuAsync(csvDosya);
            if (!csvSonuc.Basarili)
            {
                TempData["Hata"] = csvSonuc.Hata;
                return RedirectToAction(nameof(OnayListesi));
            }

            var aktifDersler = await _context.Derslers
                .Where(d => d.AktifMi && !string.IsNullOrWhiteSpace(d.DersKodu))
                .ToListAsync();

            var dersSozluk = aktifDersler
                .GroupBy(d => d.DersKodu!.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var mevcutSecimler = await _context.OgrenciDersSecimleris
                .Where(s => s.OgrenciId == ogrenciId)
                .ToListAsync();

            var aktifDersIdleri = mevcutSecimler
                .Where(s => s.Durum != "İptal Edildi" &&
                            s.Durum != "Reddedildi" &&
                            s.AkademikDurum != "Başarısız" &&
                            s.AkademikDurum != "İptal")
                .Select(s => s.DersId)
                .ToHashSet();

            var protokol = await AktifProtokoluGetirAsync(ogrenci);
            var simdi = DateTime.UtcNow.AddHours(3);
            string donemEtiketi = GuncelDonemEtiketi(simdi);

            var eklenenler = new List<OgrenciDersSecimleri>();
            var hatalar = new List<string>();

            foreach (var (satirNo, satir) in csvSonuc.Satirlar)
            {
                char ayrac = satir.Contains(';') ? ';' : ',';
                var parca = satir.Split(ayrac);
                string dersKodu = parca[0].Trim().Trim('"');

                if (dersKodu.Equals("DersKodu", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!dersSozluk.TryGetValue(dersKodu, out var ders))
                {
                    hatalar.Add($"Satır {satirNo}: '{dersKodu}' kodlu aktif ders katalogda bulunamadı.");
                    continue;
                }

                if (aktifDersIdleri.Contains(ders.DersId))
                {
                    hatalar.Add($"Satır {satirNo} ({dersKodu}): Öğrencide zaten aktif, başarılı veya muaf durumda.");
                    continue;
                }

                string hamDurum = parca.Length > 1 ? parca[1].Trim().Trim('"') : "";
                string? akademikDurum = CsvAkademikDurumCoz(hamDurum);

                if (string.IsNullOrEmpty(akademikDurum))
                {
                    hatalar.Add($"Satır {satirNo} ({dersKodu}): Geçersiz akademik durum '{hamDurum}'. (Devam Ediyor, Başarılı, Muaf, Başarısız)");
                    continue;
                }

                string? muafiyetNotu = parca.Length > 2 ? parca[2].Trim().Trim('"') : null;
                if (string.IsNullOrWhiteSpace(muafiyetNotu)) muafiyetNotu = null;

                string hamGeriye = parca.Length > 3 ? parca[3].Trim().Trim('"').ToLowerInvariant() : "";
                bool geriyeDonukMu = hamGeriye is "evet" or "1" or "true" or "e";

                int sonDeneme = mevcutSecimler
                    .Where(s => s.DersId == ders.DersId)
                    .Select(s => (int?)s.DenemeNo)
                    .Max() ?? 0;

                int? eslesenYuvaId = protokol?.Yuvalar.FirstOrDefault(y => y.AktifMi && y.DersId == ders.DersId)?.YuvaId;

                var yeniSecim = new OgrenciDersSecimleri
                {
                    OgrenciId = ogrenciId,
                    ProtokolId = protokol?.ProtokolId,
                    YuvaId = eslesenYuvaId,
                    DersId = ders.DersId,
                    DenemeNo = sonDeneme + 1,
                    DonemAdi = donemEtiketi,
                    SecimTarihi = simdi,
                    Durum = "Onaylandı ve Kilitli",
                    AkademikDurum = akademikDurum,
                    MuafiyetKanitNotu = muafiyetNotu,
                    Gerekce = null,
                    KilitliMi = true,
                    GeriyeDonukMu = geriyeDonukMu,
                    IslemYapan = User.Identity?.Name,
                    SonGuncellemeTarihi = simdi
                };

                _context.OgrenciDersSecimleris.Add(yeniSecim);
                eklenenler.Add(yeniSecim);
                aktifDersIdleri.Add(ders.DersId);
            }

            if (eklenenler.Any())
            {
                await _context.SaveChangesAsync();

                await _audit.KaydetAsync(
                    "OgrenciDersSecimleri",
                    ogrenciId,
                    "DersCsvAktarim",
                    null,
                    new
                    {
                        OgrenciNo = ogrenci.OgrenciNo,
                        EklenenDersSayisi = eklenenler.Count,
                        Dersler = eklenenler.Select(x => new { x.DersId, x.AkademikDurum, x.GeriyeDonukMu }).ToList()
                    },
                    $"Koordinatör CSV ile {eklenenler.Count} ders aktardı");

                TempData["Basari"] = $"{ogrenci.OgrenciNo} numaralı öğrenciye CSV'den {eklenenler.Count} ders eklendi.";
            }

            if (hatalar.Any())
            {
                string ozetHata = string.Join(" | ", hatalar.Take(5));
                if (hatalar.Count > 5) ozetHata += $" (+{hatalar.Count - 5} satır daha)";
                TempData["Hata"] = (eklenenler.Any() ? "Bazı satırlar atlandı: " : "Hiçbir ders eklenemedi: ") + ozetHata;
            }
            else if (!eklenenler.Any())
            {
                TempData["Hata"] = "CSV dosyasında aktarılacak geçerli ders satırı bulunamadı.";
            }

            return RedirectToAction(nameof(OnayListesi));
        }

        // KOORDİNATÖR: ÖĞRENCİ TOPLU DERS EKLEME ÖRNEK CSV ŞABLONU
        [Authorize(Roles = "Koordinator")]
        public IActionResult OgrenciDersCsvSablonIndir()
        {
            var sb = new StringBuilder();
            sb.AppendLine("DersKodu;AkademikDurum;MuafiyetKanitNotu;GeriyeDonuk");
            sb.AppendLine("3301151;Muaf;Dipnot 1 - Ana dalda alindi;Evet");
            sb.AppendLine("3301351;Devam Ediyor;;Hayir");
            sb.AppendLine("3301352;Başarılı;;Evet");

            var utf8Bom = Encoding.UTF8.GetPreamble();
            var icerikBytes = Encoding.UTF8.GetBytes(sb.ToString());
            var sonucBytes = new byte[utf8Bom.Length + icerikBytes.Length];
            Buffer.BlockCopy(utf8Bom, 0, sonucBytes, 0, utf8Bom.Length);
            Buffer.BlockCopy(icerikBytes, 0, sonucBytes, utf8Bom.Length, icerikBytes.Length);

            return File(sonucBytes, "text/csv; charset=utf-8", "ornek_ogrenci_ders_aktarim.csv");
        }

        // KOORDİNATÖR: TEK BİR DERSİ BAŞKA BİR DERSLE DEĞİŞTİRME (Sadece kilitsiz kayıtta, gerekçe zorunlu)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> DersDegistir(int secimId, int yeniDersId, string? gerekce)
        {
            var secim = await _context.OgrenciDersSecimleris.FindAsync(secimId);
            if (secim == null) return NotFound();

            TempData["AcikOgrenciId"] = secim.OgrenciId;

            if (secim.KilitliMi)
            {
                TempData["Hata"] = "Onaylandı ve kilitli bir ders doğrudan değiştirilemez. Gerekçeli iptal edip yeni ders ekleyebilirsiniz.";
                return RedirectToAction(nameof(OnayListesi));
            }

            if (string.IsNullOrWhiteSpace(gerekce))
            {
                TempData["Hata"] = "Ders değişikliği için gerekçe girmek zorunludur.";
                return RedirectToAction(nameof(OnayListesi));
            }

            if (secim.DersId == yeniDersId)
            {
                TempData["Hata"] = "Yeni ders, mevcut ders ile aynı olamaz.";
                return RedirectToAction(nameof(OnayListesi));
            }

            bool yeniDersGecerliMi = await _context.Derslers.AnyAsync(d => d.DersId == yeniDersId && d.AktifMi);
            if (!yeniDersGecerliMi)
            {
                TempData["Hata"] = "Seçilen yeni ders katalogda bulunamadı veya aktif değil.";
                return RedirectToAction(nameof(OnayListesi));
            }

            bool dersZatenVar = await _context.OgrenciDersSecimleris.AnyAsync(s =>
                s.OgrenciId == secim.OgrenciId &&
                s.DersId == yeniDersId &&
                s.SecimId != secimId &&
                s.Durum != "İptal Edildi" &&
                s.Durum != "Reddedildi" &&
                s.AkademikDurum != "İptal");

            if (dersZatenVar)
            {
                TempData["Hata"] = "Bu ders öğrencinin aktif tercih listesinde zaten mevcut! Bir ders yalnızca 1 kere tercih edilebilir.";
                return RedirectToAction(nameof(OnayListesi));
            }

            var eski = new { secim.DersId, secim.Gerekce };

            secim.DersId = yeniDersId;
            secim.Gerekce = gerekce.Trim();
            secim.IslemYapan = User.Identity?.Name;
            secim.SonGuncellemeTarihi = DateTime.UtcNow.AddHours(3);

            await _context.SaveChangesAsync();

            var yeni = new { secim.DersId, secim.Gerekce };
            await _audit.KaydetAsync("OgrenciDersSecimleri", secim.SecimId, "DersDegistir", eski, yeni, gerekce.Trim());

            TempData["Basari"] = "Öğrencinin dersi gerekçesiyle birlikte güncellendi.";
            return RedirectToAction(nameof(OnayListesi));
        }

        // KOORDİNATÖR: DERSİN AKADEMİK DURUMUNU GÜNCELLEME (Başarılı / Başarısız / Muaf / Devam Ediyor)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> AkademikDurumGuncelle(int secimId, string akademikDurum, string? muafiyetKanitNotu, string? gerekce = null)
        {
            var secim = await _context.OgrenciDersSecimleris.FindAsync(secimId);
            if (secim == null) return NotFound();

            TempData["AcikOgrenciId"] = secim.OgrenciId;

            if (!GecerliAkademikDurumlar.Contains(akademikDurum))
            {
                TempData["Hata"] = "Geçersiz akademik durum.";
                return RedirectToAction(nameof(OnayListesi));
            }

            var eski = new { secim.AkademikDurum, secim.MuafiyetKanitNotu, secim.Gerekce };

            secim.AkademikDurum = akademikDurum;
            secim.MuafiyetKanitNotu = string.IsNullOrWhiteSpace(muafiyetKanitNotu) ? null : muafiyetKanitNotu.Trim();
            if (!string.IsNullOrWhiteSpace(gerekce))
            {
                secim.Gerekce = gerekce.Trim();
            }
            secim.IslemYapan = User.Identity?.Name;
            secim.SonGuncellemeTarihi = DateTime.UtcNow.AddHours(3);

            await _context.SaveChangesAsync();

            var yeni = new { secim.AkademikDurum, secim.MuafiyetKanitNotu, secim.Gerekce };
            await _audit.KaydetAsync(
                "OgrenciDersSecimleri",
                secim.SecimId,
                "AkademikDurum",
                eski,
                yeni,
                string.IsNullOrWhiteSpace(gerekce) ? $"Akademik durum '{akademikDurum}' olarak güncellendi" : gerekce.Trim());

            TempData["Basari"] = $"Dersin akademik durumu '{akademikDurum}' olarak güncellendi.";
            return RedirectToAction(nameof(OnayListesi));
        }

        // KOORDİNATÖR: GEREKÇELİ DERS İPTALİ (FİZİKSEL SİLME KESİNLİKLE YAPILMAZ!)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> DersIptalEt(int secimId, string? gerekce)
        {
            var secim = await _context.OgrenciDersSecimleris.FindAsync(secimId);
            if (secim == null) return NotFound();

            TempData["AcikOgrenciId"] = secim.OgrenciId;

            if (string.IsNullOrWhiteSpace(gerekce))
            {
                TempData["Hata"] = "Ders iptali için gerekçe yazmak zorunludur.";
                return RedirectToAction(nameof(OnayListesi));
            }

            var eski = new { secim.Durum, secim.AkademikDurum, secim.KilitliMi, secim.Gerekce };

            secim.Durum = "İptal Edildi";
            secim.AkademikDurum = "İptal";
            secim.KilitliMi = true;
            secim.Gerekce = gerekce.Trim();
            secim.IslemYapan = User.Identity?.Name;
            secim.SonGuncellemeTarihi = DateTime.UtcNow.AddHours(3);

            await _context.SaveChangesAsync();

            var yeni = new { secim.Durum, secim.AkademikDurum, secim.KilitliMi, secim.Gerekce };
            await _audit.KaydetAsync("OgrenciDersSecimleri", secim.SecimId, "DersIptal", eski, yeni, gerekce.Trim());

            TempData["Basari"] = "Ders kaydı silinmeden 'İptal Edildi' durumuna alındı ve loglandı.";
            return RedirectToAction(nameof(OnayListesi));
        }

        // KOORDİNATÖR: MERKEZİ DURUM GÜNCELLEME (Onayla ve Kilitle / Gerekçeli Ret / Düzeltme İste / İptal Et)
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public async Task<IActionResult> SecimDurumGuncelle(int ogrenciId, string yeniDurum, string? gerekce)
        {
            TempData["AcikOgrenciId"] = ogrenciId;

            var izinliDurumlar = new[] { "Onaylandı ve Kilitli", "Reddedildi", "Düzeltme İstendi", "İptal Edildi" };
            if (!izinliDurumlar.Contains(yeniDurum)) return BadRequest();

            if (yeniDurum != "Onaylandı ve Kilitli" && string.IsNullOrWhiteSpace(gerekce))
            {
                TempData["Hata"] = $"'{yeniDurum}' işlemi için gerekçe girmek zorunludur.";
                return RedirectToAction(nameof(OnayListesi));
            }

            var bekleyenSecimler = await _context.OgrenciDersSecimleris
                .Where(s => s.OgrenciId == ogrenciId && !s.KilitliMi)
                .ToListAsync();

            if (!bekleyenSecimler.Any())
            {
                TempData["Hata"] = "Bu öğrencinin üzerinde işlem yapılabilecek kilitsiz ders seçimi bulunamadı.";
                return RedirectToAction(nameof(OnayListesi));
            }

            var simdi = DateTime.UtcNow.AddHours(3);
            bool kilitlenecekMi = (yeniDurum == "Onaylandı ve Kilitli" || yeniDurum == "Reddedildi" || yeniDurum == "İptal Edildi");
            string eskiDurumlar = string.Join(", ", bekleyenSecimler.Select(x => x.Durum).Distinct());
            string etkilenenSecimIdler = string.Join(", ", bekleyenSecimler.Select(x => x.SecimId).OrderBy(id => id));
            string? temizGerekce = string.IsNullOrWhiteSpace(gerekce) ? null : gerekce.Trim();

            foreach (var secim in bekleyenSecimler)
            {
                secim.Durum = yeniDurum;
                secim.KilitliMi = kilitlenecekMi;
                if (yeniDurum == "İptal Edildi" || yeniDurum == "Reddedildi")
                {
                    secim.AkademikDurum = "İptal";
                }
                secim.Gerekce = temizGerekce;
                secim.IslemYapan = User.Identity?.Name;
                secim.SonGuncellemeTarihi = simdi;
            }

            await _context.SaveChangesAsync();

            await _audit.KaydetAsync(
                "OgrenciDersSecimleri",
                ogrenciId,
                yeniDurum,
                new
                {
                    OgrenciId = ogrenciId,
                    Durum = eskiDurumlar,
                    KilitliMi = false,
                    DersSayisi = bekleyenSecimler.Count,
                    SecimIdler = etkilenenSecimIdler
                },
                new
                {
                    OgrenciId = ogrenciId,
                    Durum = yeniDurum,
                    KilitliMi = kilitlenecekMi,
                    DersSayisi = bekleyenSecimler.Count,
                    SecimIdler = etkilenenSecimIdler,
                    Gerekce = temizGerekce
                },
                temizGerekce ?? $"Koordinatör {bekleyenSecimler.Count} ders kaydını '{yeniDurum}' olarak sonuçlandırdı");

            TempData["Basari"] = $"Öğrencinin {bekleyenSecimler.Count} ders seçimi '{yeniDurum}' olarak sonuçlandırıldı.";
            return RedirectToAction(nameof(OnayListesi));
        }

        // GERİYE DÖNÜK UYUMLULUK
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public Task<IActionResult> SecimOnayla(int ogrenciId, string? gerekce)
            => SecimDurumGuncelle(ogrenciId, "Onaylandı ve Kilitli", gerekce);

        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = "Koordinator")]
        public Task<IActionResult> SecimReddet(int ogrenciId, string? gerekce)
            => SecimDurumGuncelle(ogrenciId, "Reddedildi", gerekce);
    }
}

namespace cift_anadal_yandal.Models
{
    public class OgrenciDersOzet
    {
        public int HedefAkts { get; set; }
        public int TamamlananAkts { get; set; }
        public int MuafAkts { get; set; }
        public int DevamEdenAkts { get; set; }
        public int KalanAkts { get; set; }
        public int HedefDersSayisi { get; set; }
        public int TamamlananDersSayisi { get; set; }
        public int KalanDersSayisi { get; set; }
    }
}