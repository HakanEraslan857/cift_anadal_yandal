using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using cift_anadal_yandal.Models;

namespace cift_anadal_yandal.Services;

public class YonergeKontrolServisi
{
    private readonly CiftAnadalYandalDbContext _context;

    public YonergeKontrolServisi(CiftAnadalYandalDbContext context)
    {
        _context = context;
    }

    public async Task<(int SurumId, List<BasvuruKuralKontrolleri> Sonuclar)> BasvuruyuDenetleVeKaydetAsync(Basvurular basvuru, Ogrenciler ogrenci)
    {
        var aktifSurum = await _context.YonergeKuralSurumleris
            .Include(s => s.Kurallar)
            .FirstOrDefaultAsync(s => s.ProgramTuru == basvuru.BasvuruTuru && s.AktifMi);

        if (aktifSurum == null)
            throw new InvalidOperationException($"{basvuru.BasvuruTuru} için aktif yönerge kural sürümü bulunamadı.");

        var sonuclar = new List<BasvuruKuralKontrolleri>();
        var kurallar = aktifSurum.Kurallar.ToDictionary(k => k.KuralKodu);
        decimal gno = ogrenci.GenelNotOrtalamasi;

        // 1. Minimum GNO Kontrolü
        if (kurallar.TryGetValue("MIN_BASVURU_GNO", out var kGno))
        {
            sonuclar.Add(Olustur(basvuru.BasvuruId, aktifSurum.SurumId, kGno,
                $">= {kGno.SayisalDeger:0.00}", $"{gno:0.00}", gno >= kGno.SayisalDeger));
        }

        // 2. Başvuru Dönemi Kontrolü (Program süresine göre dinamik kural kodu)
        string minKod = ogrenci.ProgramSuresiYil == 2 ? "MIN_DONEM_ONLISANS" : "MIN_DONEM_LISANS";
        string maxKod = ogrenci.ProgramSuresiYil switch
        {
            2 => "MAX_DONEM_ONLISANS",
            5 => "MAX_DONEM_5Y",
            6 => "MAX_DONEM_6Y",
            _ => "MAX_DONEM_4Y"
        };

        if (kurallar.TryGetValue(minKod, out var kMinDonem) && kurallar.TryGetValue(maxKod, out var kMaxDonem))
        {
            bool donemUygun = ogrenci.MevcutYariyil >= (int)kMinDonem.SayisalDeger &&
                              ogrenci.MevcutYariyil <= (int)kMaxDonem.SayisalDeger;
            sonuclar.Add(new BasvuruKuralKontrolleri
            {
                BasvuruId = basvuru.BasvuruId,
                SurumId = aktifSurum.SurumId,
                KuralKodu = "BASVURU_DONEM_ARALIGI",
                KuralAdi = "Başvuru Yarıyıl Aralığı",
                YonergeMaddesi = kMinDonem.YonergeMaddesi,
                BeklenenDeger = $"{(int)kMinDonem.SayisalDeger}. - {(int)kMaxDonem.SayisalDeger}. Yarıyıl",
                OgrenciDegeri = $"{ogrenci.MevcutYariyil}. Yarıyıl",
                GectiMi = donemUygun,
                KontrolTarihi = DateTime.Now
            });
        }

        // 3. Tüm Dersleri Başarmış Olma Şartı (ÇAP Md.5/1-d & Yandal Md.5/1-d)
        sonuclar.Add(new BasvuruKuralKontrolleri
        {
            BasvuruId = basvuru.BasvuruId,
            SurumId = aktifSurum.SurumId,
            KuralKodu = "TUM_DERSLER_BASARILI",
            KuralAdi = "Başvurduğu Döneme Kadar Tüm Dersleri Başarmış Olma",
            YonergeMaddesi = basvuru.BasvuruTuru == "Yandal" ? "Yan Dal Yönergesi Madde 5/1-d" : "ÇAP Yönergesi Madde 5/1-d",
            BeklenenDeger = "Evet",
            OgrenciDegeri = ogrenci.TumDerslerBasariliMi ? "Evet" : "Hayır",
            GectiMi = ogrenci.TumDerslerBasariliMi,
            KontrolTarihi = DateTime.Now
        });

        // 4. ÇAP Özel: En Üst %20 veya Taban Puan Şartı
        if (basvuru.BasvuruTuru == "Çift Anadal" && kurallar.TryGetValue("BASARI_SIRASI_YUZDE", out var kYuzde))
        {
            bool yuzdeUygun = (ogrenci.BasariSirasiYuzde.HasValue && ogrenci.BasariSirasiYuzde.Value <= kYuzde.SayisalDeger)
                              || ogrenci.TabanPuanSaglaniyorMu;
            sonuclar.Add(Olustur(basvuru.BasvuruId, aktifSurum.SurumId, kYuzde,
                $"İlk %{kYuzde.SayisalDeger:0.##} veya Taban Puan",
                ogrenci.TabanPuanSaglaniyorMu ? "Taban Puan Sağlanıyor" : (ogrenci.BasariSirasiYuzde.HasValue ? $"%{ogrenci.BasariSirasiYuzde:0.##}" : "Girilmedi"),
                yuzdeUygun));
        }

        // 5. Yandal Özel: Aynı Yandaldan Kaydı Silinmeme Şartı (Md. 7/11)
        if (basvuru.BasvuruTuru == "Yandal")
        {
            sonuclar.Add(new BasvuruKuralKontrolleri
            {
                BasvuruId = basvuru.BasvuruId,
                SurumId = aktifSurum.SurumId,
                KuralKodu = "YANDAL_TEKRAR_KAYIT_YASAGI",
                KuralAdi = "Aynı Yan Dal Programından Kaydı Silinmemiş Olma",
                YonergeMaddesi = "Yan Dal Yönergesi Madde 7/11",
                BeklenenDeger = "Kaydı Silinmemiş",
                OgrenciDegeri = ogrenci.AyniYandaldanKaydiSilindiMi ? "Daha Önce Kaydı Silinmiş" : "Uygun",
                GectiMi = !ogrenci.AyniYandaldanKaydiSilindiMi,
                KontrolTarihi = DateTime.Now
            });
        }

        basvuru.KuralSurumId = aktifSurum.SurumId;
        _context.BasvuruKuralKontrolleris.AddRange(sonuclar);
        await _context.SaveChangesAsync();

        return (aktifSurum.SurumId, sonuclar);
    }

    private static BasvuruKuralKontrolleri Olustur(int basvuruId, int surumId, YonergeKurallari kural, string beklenen, string ogrenciDeger, bool gecti)
        => new()
        {
            BasvuruId = basvuruId,
            SurumId = surumId,
            KuralKodu = kural.KuralKodu,
            KuralAdi = kural.KuralAdi,
            YonergeMaddesi = kural.YonergeMaddesi,
            BeklenenDeger = beklenen,
            OgrenciDegeri = ogrenciDeger,
            GectiMi = gecti,
            KontrolTarihi = DateTime.Now
        };
}