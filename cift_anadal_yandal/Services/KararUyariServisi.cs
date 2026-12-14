using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using cift_anadal_yandal.Models;

namespace cift_anadal_yandal.Services;

public class DonemSonuIslemSonuc
{
    public bool KritikRiskVar { get; set; }
    public bool UyariVar { get; set; }
    public List<string> Mesajlar { get; set; } = new();
}

public class KararUyariServisi
{
    private readonly CiftAnadalYandalDbContext _context;

    public KararUyariServisi(CiftAnadalYandalDbContext context)
    {
        _context = context;
    }

    // Hem virgüllü (2,75) hem noktalı (2.75) GANO girişini güvenli ayrıştırır ve 0-4 aralığını denetler
    public static bool GnoAyristir(string? hamDeger, bool zorunlu, out decimal? sonuc, out string hata)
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
            hata = "Geçerli bir sayısal GANO giriniz (Örn: 2,75 veya 2.75).";
            return false;
        }

        if (!decimal.TryParse(temiz.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal deger))
        {
            hata = "Geçerli bir sayısal GANO giriniz (Örn: 2,75 veya 2.75).";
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

    // Tekil değerlendirme ve toplu dönem sonu CSV aktarımı için ortak kural işleyici
    public DonemSonuIslemSonuc DonemSonuVeriIsle(
        Ogrenciler ogrenci,
        decimal anaDalGno,
        decimal? yandalGno,
        string dersAlmaDurumu,
        Dictionary<string, YonergeKurallari> kurallar)
    {
        var sonuc = new DonemSonuIslemSonuc();
        string programTuru = ogrenci.BasvuruTuru ?? "Çift Anadal";

        ogrenci.GenelNotOrtalamasi = anaDalGno;

        if (programTuru == "Çift Anadal")
        {
            decimal ilkEsik = kurallar.TryGetValue("ILK_GNO_DUSUS_ESIGI", out var kIlk) ? kIlk.SayisalDeger : 2.50m;
            decimal ikinciEsik = kurallar.TryGetValue("IKINCI_GNO_DUSUS_ESIGI", out var kIkinci) ? kIkinci.SayisalDeger : 2.72m;

            if (anaDalGno < ikinciEsik)
            {
                ogrenci.GnoAltinaDusmeSayisi += 1;

                if (ogrenci.GnoAltinaDusmeSayisi >= 2)
                {
                    sonuc.KritikRiskVar = true;
                    sonuc.Mesajlar.Add($"ÇAP GNO ikinci kez {ikinciEsik:0.00} altına düştü (Kayıt silme riski).");
                }
                else
                {
                    sonuc.UyariVar = true;
                    sonuc.Mesajlar.Add(anaDalGno < ilkEsik
                        ? $"ÇAP GNO ilk kez {ilkEsik:0.00} altına düştü (1. tolerans kullanıldı)."
                        : $"ÇAP GNO {ikinciEsik:0.00} altında (1. uyarı kaydedildi).");
                }
            }
        }
        else // Yandal
        {
            decimal anaSilEsik = kurallar.TryGetValue("ANADAL_SILINME_GNO", out var kAnaSil) ? kAnaSil.SayisalDeger : 2.30m;
            decimal ydSilEsik = kurallar.TryGetValue("YANDAL_SILINME_GNO", out var kYdSil) ? kYdSil.SayisalDeger : 2.00m;

            if (anaDalGno < anaSilEsik)
            {
                sonuc.KritikRiskVar = true;
                sonuc.Mesajlar.Add($"Ana dal GNO {anaSilEsik:0.00} altında (Yan Dal kayıt silme riski).");
            }

            if (yandalGno.HasValue)
            {
                ogrenci.YandalGno = yandalGno.Value;

                if (yandalGno.Value < ydSilEsik)
                {
                    ogrenci.GnoAltinaDusmeSayisi += 1;
                    if (ogrenci.GnoAltinaDusmeSayisi >= 2)
                    {
                        sonuc.KritikRiskVar = true;
                        sonuc.Mesajlar.Add($"Yan Dal GNO üst üste {ogrenci.GnoAltinaDusmeSayisi} dönem {ydSilEsik:0.00} altında (Kayıt silme riski).");
                    }
                    else
                    {
                        sonuc.UyariVar = true;
                        sonuc.Mesajlar.Add($"Yan Dal GNO {ydSilEsik:0.00} altında (1. dönem).");
                    }
                }
                else
                {
                    ogrenci.GnoAltinaDusmeSayisi = 0; // Üst üste şartı sıfırlanır
                }
            }
        }

        // Ders alma / devam durumu güncellemesi
        int maxDersAlmama = kurallar.TryGetValue("MAX_UST_USTE_DERS_ALMAMA", out var kDers)
            ? (int)kDers.SayisalDeger
            : 2;

        if (dersAlmaDurumu == "Aldi")
        {
            ogrenci.UstUsteDersAlmamaDonemSayisi = 0;
        }
        else if (dersAlmaDurumu == "IzinsizAlmadi")
        {
            ogrenci.UstUsteDersAlmamaDonemSayisi += 1;

            if (ogrenci.UstUsteDersAlmamaDonemSayisi >= maxDersAlmama)
            {
                sonuc.KritikRiskVar = true;
                sonuc.Mesajlar.Add($"Üst üste {ogrenci.UstUsteDersAlmamaDonemSayisi} dönem izinsiz ders alınmadı (Kayıt silme riski).");
            }
            else
            {
                sonuc.UyariVar = true;
                sonuc.Mesajlar.Add($"1 dönem izinsiz ders alınmadı (Sınır: {maxDersAlmama} dönem).");
            }
        }
        // "Izinli" durumunda mevcut sayaç korunur

        return sonuc;
    }

    public async Task<List<OgrenciKararUyariOzet>> TumOgrencilerIcinUyarilariHesaplaAsync()
    {
        var onayliOgrenciIdleri = await _context.Basvurulars
            .Where(b => b.Durum == "Onaylandı" || b.Durum == "Kabul Edildi" || b.Durum == "Onaylandı ve Kilitli")
            .Select(b => b.OgrenciId)
            .Distinct()
            .ToListAsync();

        var ogrenciler = await _context.Ogrencilers
            .Include(o => o.AnaBolum)
            .Where(o => onayliOgrenciIdleri.Contains(o.OgrenciId))
            .OrderBy(o => o.ProgramDurumu != "Aktif")
            .ThenBy(o => o.OgrenciNo)
            .ToListAsync();

        var aktifSurumler = await _context.YonergeKuralSurumleris
            .Include(s => s.Kurallar)
            .Where(s => s.AktifMi)
            .ToListAsync();

        var protokoller = await _context.Protokollers
            .Include(p => p.Yuvalar)
            .Where(p => p.AktifMi)
            .ToListAsync();

        var tumSecimler = await _context.OgrenciDersSecimleris
            .Include(s => s.Ders)
            .Include(s => s.Yuva)
            .ToListAsync();

        var aktifTranskriptDonemleri = await _context.DonemSonuTranskriptDonemleris
            .Where(d => d.AktifMi)
            .ToListAsync();

        var aktifBelgeler = await _context.Belgelers
            .Where(b => b.AktifSurumMu)
            .ToListAsync();

        var bekleyenTalepler = await _context.BelgeTalepleris
            .Where(t => t.Durum == "Bekliyor")
            .ToListAsync();

        var tumKararlar = await _context.ProgramKararlaris
            .OrderByDescending(k => k.KararTarihi)
            .ToListAsync();

        var sonuclar = new List<OgrenciKararUyariOzet>();

        foreach (var ogr in ogrenciler)
        {
            string programTuru = ogr.BasvuruTuru ?? "Çift Anadal";
            var surum = aktifSurumler.FirstOrDefault(s => s.ProgramTuru == programTuru);
            var kurallar = surum?.Kurallar.ToDictionary(k => k.KuralKodu) ?? new Dictionary<string, YonergeKurallari>();

            var protokol = protokoller.FirstOrDefault(p => p.ProgramTuru == programTuru && p.KaynakBolumId == ogr.AnaBolumId)
                           ?? protokoller.FirstOrDefault(p => p.ProgramTuru == programTuru);

            int hedefAkts = protokol?.HedefAkts ?? 0;
            int hedefDers = protokol?.Yuvalar.Count(y => y.AktifMi) ?? 0;

            if (hedefAkts == 0 && kurallar.TryGetValue("MIN_SECIM_AKTS", out var kMinAkts))
                hedefAkts = (int)kMinAkts.SayisalDeger;
            if (hedefDers == 0 && kurallar.TryGetValue("MIN_SECIM_DERS_SAYISI", out var kMinDers))
                hedefDers = (int)kMinDers.SayisalDeger;

            var ogrSecimleri = tumSecimler
                .Where(s => s.OgrenciId == ogr.OgrenciId && s.Durum != "İptal Edildi" && s.Durum != "Reddedildi")
                .GroupBy(s => s.YuvaId.HasValue ? $"Y_{s.YuvaId}" : $"D_{s.DersId}")
                .Select(g => g.OrderByDescending(x => x.DenemeNo).ThenByDescending(x => x.SecimId).First())
                .ToList();

            int tamamlananAkts = ogrSecimleri.Where(x => x.AkademikDurum == "Başarılı")
                .Sum(x => x.Yuva?.GerekliAkts ?? x.Ders?.Akts ?? 0);
            int muafAkts = ogrSecimleri.Where(x => x.AkademikDurum == "Muaf")
                .Sum(x => x.Yuva?.GerekliAkts ?? x.Ders?.Akts ?? 0);
            int toplamKazanilanAkts = tamamlananAkts + muafAkts;
            int tamamlananDers = ogrSecimleri.Count(x => x.AkademikDurum == "Başarılı" || x.AkademikDurum == "Muaf");

            var uyarilar = new List<SistemUyarisi>();

            if (ogr.ProgramDurumu == "Aktif")
            {
                // 1. MEZUNİYET / SERTİFİKA UYGUNLUK UYARISI
                if (programTuru == "Çift Anadal")
                {
                    if (kurallar.TryGetValue("MIN_MEZUNIYET_GNO", out var kMezGno) &&
                        hedefAkts > 0 && toplamKazanilanAkts >= hedefAkts && ogr.GenelNotOrtalamasi >= kMezGno.SayisalDeger)
                    {
                        uyarilar.Add(new SistemUyarisi
                        {
                            Tip = "Mezuniyet",
                            Seviye = "success",
                            Baslik = "ÇAP Mezuniyet Adayı",
                            Mesaj = $"Kazanılan {toplamKazanilanAkts}/{hedefAkts} AKTS ve Ana Dal GNO ({ogr.GenelNotOrtalamasi:0.00} >= {kMezGno.SayisalDeger:0.00}) şartı sağlanıyor. Ana dal mezuniyeti kontrol edilerek karar verilebilir.",
                            YonergeMaddesi = kMezGno.YonergeMaddesi
                        });
                    }

                    // 2. ÇAP KAYIT SİLME RİSKİ (GANO düşüşü - Md. 9/1-e)
                    kurallar.TryGetValue("IKINCI_GNO_DUSUS_ESIGI", out var kIkinci);
                    kurallar.TryGetValue("ILK_GNO_DUSUS_ESIGI", out var kIlk);
                    decimal ikinciEsik = kIkinci?.SayisalDeger ?? 2.72m;
                    decimal ilkEsik = kIlk?.SayisalDeger ?? 2.50m;
                    string gnoMadde = kIkinci?.YonergeMaddesi ?? kIlk?.YonergeMaddesi ?? "ÇAP Yönergesi Madde 9/1-e";

                    if (ogr.GnoAltinaDusmeSayisi >= 2)
                    {
                        uyarilar.Add(new SistemUyarisi
                        {
                            Tip = "KayitSilmeRiski",
                            Seviye = "danger",
                            Baslik = "ÇAP Kayıt Silme Riski (2. GNO Düşüşü)",
                            Mesaj = $"Öğrencinin ana dal GNO'su ({ogr.GenelNotOrtalamasi:0.00}) toplam {ogr.GnoAltinaDusmeSayisi} kez {ikinciEsik:0.00} sınırının altına düştü. Kayıt silme / Yan Dal geçiş hakkı değerlendirilmeli.",
                            YonergeMaddesi = gnoMadde
                        });
                    }
                    else if (ogr.GenelNotOrtalamasi < ilkEsik || (ogr.GnoAltinaDusmeSayisi == 1 && ogr.GenelNotOrtalamasi < ikinciEsik))
                    {
                        uyarilar.Add(new SistemUyarisi
                        {
                            Tip = "KayitSilmeRiski",
                            Seviye = "warning",
                            Baslik = "ÇAP GNO Düşüş Uyarısı (1. Kez)",
                            Mesaj = $"Ana dal GNO ({ogr.GenelNotOrtalamasi:0.00}) sınırın altında (bir defaya mahsus tolerans; ikinci kez {ikinciEsik:0.00} altına düşerse kayıt silinir).",
                            YonergeMaddesi = gnoMadde
                        });
                    }
                    else if (ogr.GnoAltinaDusmeSayisi == 1)
                    {
                        uyarilar.Add(new SistemUyarisi
                        {
                            Tip = "KayitSilmeRiski",
                            Seviye = "info",
                            Baslik = "ÇAP GNO Toleransı Kullanılmış",
                            Mesaj = $"GNO şu an sınır üzerinde ({ogr.GenelNotOrtalamasi:0.00}), ancak öğrenci daha önce 1 kez sınır altına düştüğü için tekrar {ikinciEsik:0.00} altına düşerse kayıt silme riski doğar.",
                            YonergeMaddesi = gnoMadde
                        });
                    }
                }
                else // Yandal
                {
                    decimal yandalOrt = ogr.YandalGno ?? ogr.GenelNotOrtalamasi;
                    if (kurallar.TryGetValue("MIN_MEZUNIYET_GNO", out var kSertGno) &&
                        hedefAkts > 0 && toplamKazanilanAkts >= hedefAkts &&
                        tamamlananDers >= hedefDers && yandalOrt >= kSertGno.SayisalDeger)
                    {
                        uyarilar.Add(new SistemUyarisi
                        {
                            Tip = "Sertifika",
                            Seviye = "success",
                            Baslik = "Yan Dal Sertifikası Adayı",
                            Mesaj = $"{toplamKazanilanAkts}/{hedefAkts} AKTS, {tamamlananDers}/{hedefDers} ders ve GNO ({yandalOrt:0.00} >= {kSertGno.SayisalDeger:0.00}) şartı sağlanıyor.",
                            YonergeMaddesi = kSertGno.YonergeMaddesi
                        });
                    }

                    // Yan Dal Ana Dal GNO Kayıt Silme Riski (Md. 7/5)
                    if (kurallar.TryGetValue("ANADAL_SILINME_GNO", out var kAnaSil) &&
                        ogr.GenelNotOrtalamasi < kAnaSil.SayisalDeger)
                    {
                        uyarilar.Add(new SistemUyarisi
                        {
                            Tip = "KayitSilmeRiski",
                            Seviye = "danger",
                            Baslik = "Yan Dal Kayıt Silme Riski (Ana Dal GNO)",
                            Mesaj = $"Ana dal GNO ({ogr.GenelNotOrtalamasi:0.00}) {kAnaSil.SayisalDeger:0.00} eşiğinin altında.",
                            YonergeMaddesi = kAnaSil.YonergeMaddesi
                        });
                    }

                    // Yan Dal Kendi GNO Düşüşü (Md. 7/6 — Üst üste 2 dönem < 2.00)
                    if (kurallar.TryGetValue("YANDAL_SILINME_GNO", out var kYdSil) &&
                        ogr.YandalGno.HasValue && ogr.YandalGno.Value < kYdSil.SayisalDeger)
                    {
                        if (ogr.GnoAltinaDusmeSayisi >= 2)
                        {
                            uyarilar.Add(new SistemUyarisi
                            {
                                Tip = "KayitSilmeRiski",
                                Seviye = "danger",
                                Baslik = "Yan Dal Kayıt Silme Riski (Üst Üste 2 Dönem GNO < 2,00)",
                                Mesaj = $"Yan dal GNO ({ogr.YandalGno:0.00}) üst üste {ogr.GnoAltinaDusmeSayisi} dönem {kYdSil.SayisalDeger:0.00} altında kaldı.",
                                YonergeMaddesi = kYdSil.YonergeMaddesi
                            });
                        }
                        else
                        {
                            uyarilar.Add(new SistemUyarisi
                            {
                                Tip = "KayitSilmeRiski",
                                Seviye = "warning",
                                Baslik = "Yan Dal GNO Sınır Altında (1. Dönem)",
                                Mesaj = $"Yan dal GNO ({ogr.YandalGno:0.00}) {kYdSil.SayisalDeger:0.00} altında (üst üste 2 dönem olursa kayıt silme değerlendirilir).",
                                YonergeMaddesi = kYdSil.YonergeMaddesi
                            });
                        }
                    }
                }

                // 3. ÜST ÜSTE DERS ALMAMA RİSKİ (ÇAP Md. 9/1-d & Yandal Md. 7/4)
                if (kurallar.TryGetValue("MAX_UST_USTE_DERS_ALMAMA", out var kDersAlmama))
                {
                    int sinir = (int)kDersAlmama.SayisalDeger;
                    if (ogr.UstUsteDersAlmamaDonemSayisi >= sinir)
                    {
                        uyarilar.Add(new SistemUyarisi
                        {
                            Tip = "KayitSilmeRiski",
                            Seviye = "danger",
                            Baslik = "Üst Üste Ders Almama — Kayıt Silme Riski",
                            Mesaj = $"Öğrenci izinli olmaksızın üst üste {ogr.UstUsteDersAlmamaDonemSayisi} dönem ders almamış (Sınır: {sinir} dönem).",
                            YonergeMaddesi = kDersAlmama.YonergeMaddesi
                        });
                    }
                    else if (ogr.UstUsteDersAlmamaDonemSayisi == 1)
                    {
                        uyarilar.Add(new SistemUyarisi
                        {
                            Tip = "KayitSilmeRiski",
                            Seviye = "warning",
                            Baslik = "İzinsiz Ders Almama Uyarısı (1. Dönem)",
                            Mesaj = $"Öğrenci izinsiz olarak 1 dönem ders almamış; gelecek dönem de almazsa kayıt silme riski doğar (Sınır: {sinir} dönem).",
                            YonergeMaddesi = kDersAlmama.YonergeMaddesi
                        });
                    }
                }

                // 4. DÖNEM SONU TRANSKRİPT ZORUNLULUĞU KONTROLÜ
                // 4. TRANSKRİPT YÜKLEME ZORUNLULUĞU KONTROLÜ
                var aktifTranskript = aktifTranskriptDonemleri
                    .OrderByDescending(d => d.OlusturmaTarihi)
                    .FirstOrDefault();

                if (aktifTranskript != null)
                {
                    bool yuklediMi = aktifBelgeler.Any(b =>
                        b.OgrenciId == ogr.OgrenciId &&
                        b.BelgeTuru == "DonemSonuTranskript" &&
                        (b.YuklemeTarihi >= aktifTranskript.OlusturmaTarihi || b.DonemAdi == aktifTranskript.DonemAdi));

                    if (!yuklediMi)
                    {
                        uyarilar.Add(new SistemUyarisi
                        {
                            Tip = "TranskriptEksik",
                            Seviye = "warning",
                            Baslik = "Güncel Transkript Yüklenmedi",
                            Mesaj = "Transkript yükleme zorunluluğu açık; öğrenci henüz güncel transkriptini yüklememiş.",
                            YonergeMaddesi = "Başarı ve Devam Takibi"
                        });
                    }
                }

                // 5. BEKLEYEN EK BELGE TALEPLERİ
                int bekleyenSayisi = bekleyenTalepler.Count(t => t.OgrenciId == ogr.OgrenciId);
                if (bekleyenSayisi > 0)
                {
                    uyarilar.Add(new SistemUyarisi
                    {
                        Tip = "EkBelgeBekliyor",
                        Seviye = "info",
                        Baslik = $"{bekleyenSayisi} Ek Belge Talebi Bekliyor",
                        Mesaj = "Koordinatör tarafından talep edilen ek belge henüz yüklenmemiş.",
                        YonergeMaddesi = "Belge Takibi"
                    });
                }
            }

            sonuclar.Add(new OgrenciKararUyariOzet
            {
                Ogrenci = ogr,
                TamamlananAkts = tamamlananAkts,
                MuafAkts = muafAkts,
                HedefAkts = hedefAkts,
                TamamlananDersSayisi = tamamlananDers,
                HedefDersSayisi = hedefDers,
                Uyarilar = uyarilar,
                GecmisKararlar = tumKararlar.Where(k => k.OgrenciId == ogr.OgrenciId).ToList()
            });
        }

        return sonuclar;
    }
}