using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using cift_anadal_yandal.Models;

namespace cift_anadal_yandal.Controllers
{
    [Authorize(Roles = "Koordinator,BolumBaskani")]
    public class IslemKayitlariController : Controller
    {
        private readonly CiftAnadalYandalDbContext _context;

        public IslemKayitlariController(CiftAnadalYandalDbContext context)
        {
            _context = context;
        }

        private IQueryable<IslemKayitlari> FiltreliSorguGetir(
            int? siraNo,
            string? kullanici,
            DateTime? tarih)
        {
            var sorgu = _context.IslemKayitlaris.AsNoTracking().AsQueryable();

            if (siraNo.HasValue && siraNo.Value > 0)
            {
                sorgu = sorgu.Where(x => x.LogId == siraNo.Value);
            }

            if (!string.IsNullOrWhiteSpace(kullanici))
            {
                var aranan = kullanici.Trim();
                sorgu = sorgu.Where(x => x.KullaniciAdi.Contains(aranan));
            }

            if (tarih.HasValue)
            {
                var gunBaslangic = tarih.Value.Date;
                var gunBitis = gunBaslangic.AddDays(1).AddTicks(-1);
                sorgu = sorgu.Where(x => x.IslemTarihi >= gunBaslangic && x.IslemTarihi <= gunBitis);
            }

            return sorgu.OrderByDescending(x => x.LogId);
        }

        // GET: IslemKayitlari
        public async Task<IActionResult> Index(
            int? siraNo,
            string? kullanici,
            DateTime? tarih)
        {
            var kayitlar = await FiltreliSorguGetir(siraNo, kullanici, tarih)
                .Take(100)
                .ToListAsync();

            return View(kayitlar);
        }

        // GET: IslemKayitlari/CsvIndir
        public async Task<IActionResult> CsvIndir(
            int? siraNo,
            string? kullanici,
            DateTime? tarih)
        {
            var kayitlar = await FiltreliSorguGetir(siraNo, kullanici, tarih)
                .Take(5000)
                .ToListAsync();

            static string TurkceCoz(string? metin)
            {
                if (string.IsNullOrWhiteSpace(metin)) return "";
                return Regex.Replace(
                    metin,
                    @"\\u([0-9A-Fa-f]{4})",
                    m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
            }

            static string CsvHucre(string? deger)
            {
                var temiz = TurkceCoz(deger)
                    .Replace("\r\n", " ")
                    .Replace("\n", " ")
                    .Replace("\r", " ")
                    .Replace("\t", " ")
                    .Replace("\"", "\"\"");

                // CSV Formula Injection koruması (=, +, -, @ ile başlayan hücreleri etkisizleştir)
                string kirpilmis = temiz.TrimStart();
                if (kirpilmis.Length > 0 &&
                    (kirpilmis[0] == '=' || kirpilmis[0] == '+' || kirpilmis[0] == '-' || kirpilmis[0] == '@'))
                {
                    temiz = "'" + temiz;
                }

                return $"\"{temiz}\"";
            }

            var sb = new StringBuilder();
            sb.AppendLine("Sıra No;Tarih Saat;Kullanıcı Adı;Rol;Tablo;Kayıt ID;İşlem Türü;Eski Değer;Yeni Değer;Gerekçe;IP Adresi");

            foreach (var log in kayitlar)
            {
                sb.AppendLine(string.Join(";",
                    CsvHucre(log.LogId.ToString()),
                    CsvHucre(log.IslemTarihi.ToString("dd.MM.yyyy HH:mm:ss")),
                    CsvHucre(log.KullaniciAdi),
                    CsvHucre(log.KullaniciRolu),
                    CsvHucre(log.TabloAdi),
                    CsvHucre(log.KayitId),
                    CsvHucre(log.IslemTuru),
                    CsvHucre(log.EskiDeger),
                    CsvHucre(log.YeniDeger),
                    CsvHucre(log.Gerekce),
                    CsvHucre(log.IpAdresi)
                ));
            }

            var utf8Bom = Encoding.UTF8.GetPreamble();
            var icerikBytes = Encoding.UTF8.GetBytes(sb.ToString());
            var sonucBytes = new byte[utf8Bom.Length + icerikBytes.Length];
            Buffer.BlockCopy(utf8Bom, 0, sonucBytes, 0, utf8Bom.Length);
            Buffer.BlockCopy(icerikBytes, 0, sonucBytes, utf8Bom.Length, icerikBytes.Length);

            string dosyaAdi = $"islem_kayitlari_{DateTime.UtcNow.AddHours(3):yyyyMMdd_HHmm}.csv";
            return File(sonucBytes, "text/csv; charset=utf-8", dosyaAdi);
        }
    }
}