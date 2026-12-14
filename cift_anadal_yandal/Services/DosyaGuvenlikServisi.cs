using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace cift_anadal_yandal.Services;

public class DosyaKayitSonucu
{
    public bool Basarili { get; set; }
    public string? Hata { get; set; }
    public string? DepolananDosyaAdi { get; set; }
    public string? OrijinalDosyaAdi { get; set; }
    public string? IcerikTuru { get; set; }
    public long BoyutByte { get; set; }
    public string? Sha256Ozet { get; set; }
}

public class CsvOkumaSonucu
{
    public bool Basarili { get; set; }
    public string? Hata { get; set; }
    public List<(int SatirNo, string Satir)> Satirlar { get; set; } = new();
}

public class DosyaGuvenlikServisi
{
    public const long VarsayilanMaxBoyut = 5 * 1024 * 1024; // 5 MB (PDF / Görsel)
    public const long VarsayilanMaxCsvBoyut = 2 * 1024 * 1024; // 2 MB (CSV)
    public const int VarsayilanMaxCsvSatir = 1000;
    public const int VarsayilanMaxCsvSatirUzunlugu = 4096;

    // PDF ad nesnelerindeki hex kaçışlarını (#61 -> 'a') çözmek için
    private static readonly Regex PdfAdTokenRegex =
        new(@"/[a-zA-Z0-9#]+", RegexOptions.Compiled);

    // PDF içinde aktif/zararlı eylem veya betik tetikleyebilecek etiketler
    private static readonly Regex PdfTehlikeliEtiketRegex =
        new(@"/(?:javascript|js|launch|openaction|aa|embeddedfile|richmedia|xfa|submitform|importdata|gotor|gotoe)(?=[\s\(\[<\/])",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly string[] GenelZararliImzalar =
    {
        "eicar-standard-antivirus-test-file",
        "<script",
        "powershell.exe",
        "cmd.exe",
        "<?php"
    };

    public async Task<DosyaKayitSonucu> InceleVeKaydetAsync(
        IFormFile? dosya,
        string altKlasor,
        string dosyaOnEki,
        bool gorselIzniVar = false,
        long maxBoyutByte = VarsayilanMaxBoyut)
    {
        if (dosya == null || dosya.Length == 0)
            return Hata("Lütfen geçerli bir dosya seçiniz.");

        if (dosya.Length > maxBoyutByte)
            return Hata($"Dosya boyutu en fazla {maxBoyutByte / (1024 * 1024)} MB olabilir.");

        string temizAltKlasor = Path.GetFileName(altKlasor?.Trim() ?? "");
        if (string.IsNullOrWhiteSpace(temizAltKlasor) || temizAltKlasor != altKlasor?.Trim() || temizAltKlasor.Contains(".."))
            return Hata("Geçersiz hedef arşiv klasörü.");

        string orijinalAd = Path.GetFileName(dosya.FileName);
        string uzanti = Path.GetExtension(orijinalAd).ToLowerInvariant();

        var izinliUzantilar = gorselIzniVar
            ? new[] { ".pdf", ".jpg", ".jpeg", ".png" }
            : new[] { ".pdf" };

        if (!izinliUzantilar.Contains(uzanti))
            return Hata(gorselIzniVar
                ? "Yalnızca PDF, JPG ve PNG dosyaları yüklenebilir."
                : "Yalnızca PDF (.pdf) dosyaları kabul edilir.");

        // Dosyayı üst boyut sınırı zorlayarak belleğe oku
        var (boyutAsildi, baytlar) = await GuvenliBaytOkuAsync(dosya, maxBoyutByte);
        if (boyutAsildi)
            return Hata($"Dosya boyutu en fazla {maxBoyutByte / (1024 * 1024)} MB olabilir.");

        if (baytlar.Length < 8)
            return Hata("Yüklenen dosya bozuk veya eksik içerikli.");

        string icerikTuru;
        if (uzanti == ".pdf")
        {
            // Magic Bytes: %PDF- (0x25 0x50 0x44 0x46 0x2D)
            if (!(baytlar[0] == 0x25 && baytlar[1] == 0x50 && baytlar[2] == 0x44 && baytlar[3] == 0x46 && baytlar[4] == 0x2D))
                return Hata("Dosya uzantısı .pdf olsa da gerçek PDF imzası (%PDF-) taşımıyor.");

            string icerikMetin = Encoding.Latin1.GetString(baytlar);
            if (!icerikMetin.Contains("%%EOF", StringComparison.OrdinalIgnoreCase))
                return Hata("Yüklenen PDF dosyasının yapısı eksik veya bozuk (%%EOF bulunamadı).");

            // Hex ile gizlenmiş PDF adlarını (örn. /J#61vaScript) normalleştirip tara
            string normalMetin = PdfAdHexCoz(icerikMetin);
            var etiketEslesme = PdfTehlikeliEtiketRegex.Match(normalMetin);
            if (etiketEslesme.Success)
                return Hata($"Güvenlik engeli: Yüklenen PDF içinde izin verilmeyen aktif/zararlı içerik tespit edildi ({etiketEslesme.Value.Trim()}).");

            string kucukMetin = normalMetin.ToLowerInvariant();
            foreach (var imza in GenelZararliImzalar)
            {
                if (kucukMetin.Contains(imza, StringComparison.Ordinal))
                    return Hata($"Güvenlik engeli: Yüklenen PDF içinde izin verilmeyen zararlı içerik tespit edildi ({imza}).");
            }

            icerikTuru = "application/pdf";
        }
        else if (uzanti == ".jpg" || uzanti == ".jpeg")
        {
            // Magic Bytes: FF D8 FF
            if (!(baytlar[0] == 0xFF && baytlar[1] == 0xD8 && baytlar[2] == 0xFF))
                return Hata("Dosya geçerli bir JPEG imzasına sahip değil.");

            if (MetindeZararliImzaVarMi(baytlar))
                return Hata("Güvenlik engeli: Görsel dosyada zararlı betik/imza tespit edildi.");

            icerikTuru = "image/jpeg";
        }
        else // .png
        {
            // Magic Bytes: 89 50 4E 47 0D 0A 1A 0A
            if (!(baytlar[0] == 0x89 && baytlar[1] == 0x50 && baytlar[2] == 0x4E && baytlar[3] == 0x47 &&
                  baytlar[4] == 0x0D && baytlar[5] == 0x0A && baytlar[6] == 0x1A && baytlar[7] == 0x0A))
                return Hata("Dosya geçerli bir PNG imzasına sahip değil.");

            if (MetindeZararliImzaVarMi(baytlar))
                return Hata("Güvenlik engeli: Görsel dosyada zararlı betik/imza tespit edildi.");

            icerikTuru = "image/png";
        }

        string sha256 = Convert.ToHexString(SHA256.HashData(baytlar)).ToLowerInvariant();

        string klasorYolu = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "App_Data", temizAltKlasor));
        if (!Directory.Exists(klasorYolu))
            Directory.CreateDirectory(klasorYolu);

        string guvenliOnEk = new string(dosyaOnEki.Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-').ToArray());
        if (string.IsNullOrWhiteSpace(guvenliOnEk)) guvenliOnEk = "belge";

        string depolananAd = $"{guvenliOnEk}_{Guid.NewGuid():N}{uzanti}";
        string tamYol = Path.GetFullPath(Path.Combine(klasorYolu, depolananAd));

        if (!tamYol.StartsWith(klasorYolu + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return Hata("Güvenlik engeli: Geçersiz dosya kayıt yolu.");

        await File.WriteAllBytesAsync(tamYol, baytlar);

        return new DosyaKayitSonucu
        {
            Basarili = true,
            DepolananDosyaAdi = depolananAd,
            OrijinalDosyaAdi = orijinalAd,
            IcerikTuru = icerikTuru,
            BoyutByte = baytlar.Length,
            Sha256Ozet = sha256
        };
    }

    // CSV dosyalarını diske yazmadan boyut, ikili dosya (binary), satır uzunluğu ve satır sayısı yönünden denetleyip okur
    public async Task<CsvOkumaSonucu> CsvInceleVeSatirlariOkuAsync(
        IFormFile? dosya,
        long maxBoyutByte = VarsayilanMaxCsvBoyut,
        int maxSatirSayisi = VarsayilanMaxCsvSatir,
        int maxSatirUzunlugu = VarsayilanMaxCsvSatirUzunlugu)
    {
        if (dosya == null || dosya.Length == 0)
            return CsvHata("Lütfen geçerli bir .csv dosyası seçiniz.");

        string orijinalAd = Path.GetFileName(dosya.FileName);
        if (!string.Equals(Path.GetExtension(orijinalAd), ".csv", StringComparison.OrdinalIgnoreCase))
            return CsvHata("Yalnızca .csv uzantılı dosyalar kabul edilir.");

        if (dosya.Length > maxBoyutByte)
            return CsvHata($"CSV dosya boyutu en fazla {maxBoyutByte / (1024 * 1024)} MB olabilir.");

        var (boyutAsildi, baytlar) = await GuvenliBaytOkuAsync(dosya, maxBoyutByte);
        if (boyutAsildi)
            return CsvHata($"CSV dosya boyutu en fazla {maxBoyutByte / (1024 * 1024)} MB olabilir.");

        if (baytlar.Length == 0)
            return CsvHata("CSV dosyası boş.");

        // 1. İkili dosya (binary) sihirli imza kontrolü (EXE, ZIP/XLSX, PDF, ELF, PNG, JPEG, GIF)
        if (IkiliDosyaImzasiVarMi(baytlar))
            return CsvHata("Güvenlik engeli: Yüklenen dosya gerçek bir metin CSV dosyası değil (ikili dosya imzası tespit edildi).");

        // 2. Null-byte (\0) ve yazdırılamayan kontrol karakteri kontrolü
        int baslangicIndeks = (baytlar.Length >= 3 && baytlar[0] == 0xEF && baytlar[1] == 0xBB && baytlar[2] == 0xBF) ? 3 : 0;
        for (int i = baslangicIndeks; i < baytlar.Length; i++)
        {
            byte b = baytlar[i];
            if (b == 0x00 || b == 0x7F || (b < 0x20 && b != (byte)'\t' && b != (byte)'\r' && b != (byte)'\n'))
            {
                return CsvHata("Güvenlik engeli: CSV dosyasında geçersiz ikili (binary) veya kontrol karakteri tespit edildi.");
            }
        }

        string metin = Encoding.UTF8.GetString(baytlar, baslangicIndeks, baytlar.Length - baslangicIndeks);
        var satirlar = new List<(int SatirNo, string Satir)>();

        using var reader = new StringReader(metin);
        string? baslik = reader.ReadLine(); // Başlık satırını atla
        if (baslik == null)
            return CsvHata("CSV dosyası boş.");

        if (baslik.Length > maxSatirUzunlugu)
            return CsvHata($"CSV başlık satırı izin verilen azami uzunluğu ({maxSatirUzunlugu} karakter) aşıyor.");

        int satirNo = 1;
        while (true)
        {
            string? satir = reader.ReadLine();
            if (satir == null) break;

            satirNo++;
            if (string.IsNullOrWhiteSpace(satir)) continue;

            if (satir.Length > maxSatirUzunlugu)
                return CsvHata($"Satır {satirNo}: Satır uzunluğu izin verilen sınırı ({maxSatirUzunlugu} karakter) aşıyor.");

            if (satirlar.Count >= maxSatirSayisi)
                return CsvHata($"Tek seferde en fazla {maxSatirSayisi} satır CSV aktarımı yapılabilir.");

            satirlar.Add((satirNo, satir));
        }

        if (satirlar.Count == 0)
            return CsvHata("CSV dosyasında aktarılacak veri satırı bulunamadı.");

        return new CsvOkumaSonucu
        {
            Basarili = true,
            Satirlar = satirlar
        };
    }

    public string? GuvenliDosyaYoluBul(string depolananDosyaAdi, params string[] altKlasorler)
    {
        string guvenliAd = Path.GetFileName(depolananDosyaAdi ?? "");
        if (string.IsNullOrWhiteSpace(guvenliAd)) return null;

        string kokKlasor = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "App_Data"));
        foreach (var klasor in altKlasorler)
        {
            string temizKlasor = Path.GetFileName(klasor ?? "");
            if (string.IsNullOrWhiteSpace(temizKlasor)) continue;

            string klasorTamYol = Path.GetFullPath(Path.Combine(kokKlasor, temizKlasor));
            string aday = Path.GetFullPath(Path.Combine(klasorTamYol, guvenliAd));

            if (aday.StartsWith(klasorTamYol + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                File.Exists(aday))
            {
                return aday;
            }
        }
        return null;
    }

    private static async Task<(bool BoyutAsildi, byte[] Baytlar)> GuvenliBaytOkuAsync(IFormFile dosya, long maxBoyutByte)
    {
        using var stream = dosya.OpenReadStream();
        using var ms = new MemoryStream();
        var tampon = new byte[81920];
        long toplam = 0;
        int okunan;

        while ((okunan = await stream.ReadAsync(tampon, 0, tampon.Length)) > 0)
        {
            toplam += okunan;
            if (toplam > maxBoyutByte)
                return (true, Array.Empty<byte>());

            ms.Write(tampon, 0, okunan);
        }

        return (false, ms.ToArray());
    }

    private static string PdfAdHexCoz(string metin)
    {
        return PdfAdTokenRegex.Replace(metin, m =>
        {
            string token = m.Value;
            if (!token.Contains('#')) return token;

            return Regex.Replace(token, @"#([0-9A-Fa-f]{2})", hex =>
            {
                if (int.TryParse(hex.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int kod) &&
                    kod >= 0x21 && kod <= 0x7E)
                {
                    return ((char)kod).ToString();
                }
                return hex.Value;
            });
        });
    }

    private static bool IkiliDosyaImzasiVarMi(byte[] baytlar)
    {
        if (baytlar.Length >= 4)
        {
            // %PDF
            if (baytlar[0] == 0x25 && baytlar[1] == 0x50 && baytlar[2] == 0x44 && baytlar[3] == 0x46) return true;
            // ZIP / XLSX / DOCX (PK\x03\x04)
            if (baytlar[0] == 0x50 && baytlar[1] == 0x4B && baytlar[2] == 0x03 && baytlar[3] == 0x04) return true;
            // ELF
            if (baytlar[0] == 0x7F && baytlar[1] == 0x45 && baytlar[2] == 0x4C && baytlar[3] == 0x46) return true;
            // PNG
            if (baytlar[0] == 0x89 && baytlar[1] == 0x50 && baytlar[2] == 0x4E && baytlar[3] == 0x47) return true;
            // GIF
            if (baytlar[0] == 0x47 && baytlar[1] == 0x49 && baytlar[2] == 0x46 && baytlar[3] == 0x38) return true;
        }

        if (baytlar.Length >= 3)
        {
            // JPEG
            if (baytlar[0] == 0xFF && baytlar[1] == 0xD8 && baytlar[2] == 0xFF) return true;
        }

        if (baytlar.Length >= 2)
        {
            // PE / EXE / DLL (MZ)
            if (baytlar[0] == 0x4D && baytlar[1] == 0x5A) return true;
        }

        return false;
    }

    private static bool MetindeZararliImzaVarMi(byte[] baytlar)
    {
        string metin = Encoding.Latin1.GetString(baytlar).ToLowerInvariant();
        return GenelZararliImzalar.Any(imza => metin.Contains(imza, StringComparison.Ordinal));
    }

    private static DosyaKayitSonucu Hata(string mesaj) => new() { Basarili = false, Hata = mesaj };
    private static CsvOkumaSonucu CsvHata(string mesaj) => new() { Basarili = false, Hata = mesaj };
}