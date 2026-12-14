using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace cift_anadal_yandal.Models;

public class Belgeler
{
    [Key]
    public int BelgeId { get; set; }
    public int OgrenciId { get; set; }
    public int? BasvuruId { get; set; }
    public int? TalepId { get; set; }
    public string BelgeTuru { get; set; } = null!;
    public string? DonemAdi { get; set; }
    public int SurumNo { get; set; } = 1;
    public bool AktifSurumMu { get; set; } = true;
    public string DepolananDosyaAdi { get; set; } = null!;
    public string OrijinalDosyaAdi { get; set; } = null!;
    public string IcerikTuru { get; set; } = "application/pdf";
    public long DosyaBoyutuByte { get; set; }
    public string Sha256Ozet { get; set; } = null!;
    public string YukleyenKullanici { get; set; } = null!;
    public string YukleyenRol { get; set; } = null!;
    public DateTime YuklemeTarihi { get; set; } = DateTime.UtcNow.AddHours(3);
    public string? Aciklama { get; set; }

    [ForeignKey("OgrenciId")]
    public virtual Ogrenciler? Ogrenci { get; set; }

    [ForeignKey("BasvuruId")]
    public virtual Basvurular? Basvuru { get; set; }
}

public class BelgeTalepleri
{
    [Key]
    public int TalepId { get; set; }
    public int OgrenciId { get; set; }
    public string BelgeTuru { get; set; } = "EkBelge";
    public string Baslik { get; set; } = null!;
    public string Aciklama { get; set; } = null!;
    public DateTime? SonTeslimTarihi { get; set; }
    public string Durum { get; set; } = "Bekliyor";
    public string TalepEdenKullanici { get; set; } = null!;
    public DateTime OlusturmaTarihi { get; set; } = DateTime.UtcNow.AddHours(3);
    public DateTime? KarsilanmaTarihi { get; set; }

    [ForeignKey("OgrenciId")]
    public virtual Ogrenciler? Ogrenci { get; set; }
}

public class DonemSonuTranskriptDonemleri
{
    [Key]
    public int DonemId { get; set; }
    public string DonemAdi { get; set; } = null!;
    public DateTime SonTeslimTarihi { get; set; }
    public bool AktifMi { get; set; } = true;
    public string? Aciklama { get; set; }
    public string OlusturanKullanici { get; set; } = null!;
    public DateTime OlusturmaTarihi { get; set; } = DateTime.UtcNow.AddHours(3);
}

public class ProgramKararlari
{
    [Key]
    public int KararId { get; set; }
    public int OgrenciId { get; set; }
    public string ProgramTuru { get; set; } = null!;
    public string KararTuru { get; set; } = null!;
    public string? KararNo { get; set; }
    public DateTime KararTarihi { get; set; } = DateTime.UtcNow.AddHours(3);
    public string Gerekce { get; set; } = null!;
    public string? DayanakYonergeMaddesi { get; set; }
    public decimal KararAnindakiGno { get; set; }
    public int KararAnindakiTamamlananAkts { get; set; }
    public int KararAnindakiHedefAkts { get; set; }
    public string? SistemUyarisiOzeti { get; set; }
    public string KarariVerenKullanici { get; set; } = null!;
    public bool KilitliMi { get; set; } = true;

    [ForeignKey("OgrenciId")]
    public virtual Ogrenciler? Ogrenci { get; set; }
}

public class SistemUyarisi
{
    public string Tip { get; set; } = null!;      // Mezuniyet, Sertifika, KayitSilmeRiski, TranskriptEksik, EkBelgeBekliyor
    public string Seviye { get; set; } = "info";  // success, danger, warning, info
    public string Baslik { get; set; } = null!;
    public string Mesaj { get; set; } = null!;
    public string YonergeMaddesi { get; set; } = "";
}

public class OgrenciKararUyariOzet
{
    public Ogrenciler Ogrenci { get; set; } = null!;
    public int TamamlananAkts { get; set; }
    public int MuafAkts { get; set; }
    public int HedefAkts { get; set; }
    public int TamamlananDersSayisi { get; set; }
    public int HedefDersSayisi { get; set; }
    public List<SistemUyarisi> Uyarilar { get; set; } = new();
    public List<ProgramKararlari> GecmisKararlar { get; set; } = new();
}