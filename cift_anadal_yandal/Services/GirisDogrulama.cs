using System;
using System.Text.RegularExpressions;

namespace cift_anadal_yandal.Services;

public static class GirisDogrulama
{
    public const int MinimumSifreUzunlugu = 8;
    public const int MaksimumSifreUzunlugu = 64;

    // Kullanıcı adı ve rol için yalnızca harf ve rakam
    private static readonly Regex SadeceAlfanumerikRegex =
        new(@"^[a-zA-Z0-9çÇğĞıİöÖşŞüÜ]+$", RegexOptions.Compiled);

    // Şifre için izinli karakterler: harf, rakam ve güvenli özel karakterler
    // SQLi / tehlikeli karakterler (' " ; \ ` / < > ( ) ve boşluk) dışarıda bırakılır
    private static readonly Regex SifreIzinliKarakterRegex =
        new(@"^[a-zA-Z0-9çÇğĞıİöÖşŞüÜ!@#$%^&*_\-.?+]+$", RegexOptions.Compiled);

    private static readonly Regex BuyukHarfRegex =
        new(@"[A-ZÇĞİÖŞÜ]", RegexOptions.Compiled);

    private static readonly Regex KucukHarfRegex =
        new(@"[a-zçğıöşü]", RegexOptions.Compiled);

    private static readonly Regex RakamRegex =
        new(@"[0-9]", RegexOptions.Compiled);

    // 9 haneli, sadece rakam, 0 ile başlamayan öğrenci numarası
    private static readonly Regex OgrenciNoRegex =
        new(@"^[1-9][0-9]{8}$", RegexOptions.Compiled);

    public static bool SadeceHarfVeRakamMi(string? metin)
    {
        return !string.IsNullOrEmpty(metin) && SadeceAlfanumerikRegex.IsMatch(metin);
    }

    // Login aşamasında PBKDF2 DoS ve yasaklı karakter ön kontrolü (mevcut kısa şifreleri kilitlemez)
    public static bool SifreLoginOnKontrolGecerliMi(string? sifre)
    {
        return !string.IsNullOrEmpty(sifre)
            && sifre.Length <= MaksimumSifreUzunlugu
            && SifreIzinliKarakterRegex.IsMatch(sifre)
            && !sifre.Contains("--", StringComparison.Ordinal);
    }

    public static bool OgrenciNoGecerliMi(string? ogrenciNo, out string hata)
    {
        hata = "";
        if (string.IsNullOrWhiteSpace(ogrenciNo) || !OgrenciNoRegex.IsMatch(ogrenciNo.Trim()))
        {
            hata = "Öğrenci numarası 0 ile başlamayan tam 9 haneli bir sayı olmalıdır.";
            return false;
        }
        return true;
    }

    public static bool SifreGecerliMi(string? sifre, out string hata, string? kullaniciAdi = null)
    {
        hata = "";

        if (string.IsNullOrEmpty(sifre) || sifre.Length < MinimumSifreUzunlugu || sifre.Length > MaksimumSifreUzunlugu)
        {
            hata = $"Şifre en az {MinimumSifreUzunlugu}, en fazla {MaksimumSifreUzunlugu} karakter uzunluğunda olmalıdır.";
            return false;
        }

        if (!SifreIzinliKarakterRegex.IsMatch(sifre) || sifre.Contains("--", StringComparison.Ordinal))
        {
            hata = "Şifre yalnızca harf, rakam ve güvenli özel karakterler (!@#$%^&*_-.?+) içerebilir; tırnak, noktalı virgül, boşluk ve '--' kullanılamaz.";
            return false;
        }

        if (!BuyukHarfRegex.IsMatch(sifre) || !KucukHarfRegex.IsMatch(sifre) || !RakamRegex.IsMatch(sifre))
        {
            hata = "Şifre en az 1 büyük harf, 1 küçük harf ve 1 rakam içermelidir.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(kullaniciAdi) &&
            sifre.Contains(kullaniciAdi.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            hata = "Şifre kullanıcı adınızı veya öğrenci numaranızı içeremez.";
            return false;
        }

        return true;
    }
}