using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace cift_anadal_yandal.Models;

public class YonergeKuralSurumleri
{
    [Key]
    public int SurumId { get; set; }
    public string ProgramTuru { get; set; } = null!;
    public int SurumNo { get; set; }
    public string YonergeAdi { get; set; } = null!;
    public DateTime SenatoKararTarihi { get; set; }
    public string SenatoKararNo { get; set; } = null!;
    public bool AktifMi { get; set; } = true;
    public string? DegisiklikGerekcesi { get; set; }
    public string OlusturanKullanici { get; set; } = null!;
    public DateTime OlusturmaTarihi { get; set; } = DateTime.Now;

    public virtual ICollection<YonergeKurallari> Kurallar { get; set; } = new List<YonergeKurallari>();
    public virtual ICollection<YonergeMaddeleri> Maddeler { get; set; } = new List<YonergeMaddeleri>();
}

public class YonergeKurallari
{
    [Key]
    public int KuralId { get; set; }
    public int SurumId { get; set; }
    public string KuralKodu { get; set; } = null!;
    public string KuralAdi { get; set; } = null!;
    public string YonergeMaddesi { get; set; } = null!;
    public decimal SayisalDeger { get; set; }
    public string Birim { get; set; } = null!;
    public string? Aciklama { get; set; }

    [ForeignKey("SurumId")]
    public virtual YonergeKuralSurumleri? Surum { get; set; }
}

public class YonergeMaddeleri
{
    [Key]
    public int MaddeId { get; set; }
    public int SurumId { get; set; }
    public int SiraNo { get; set; }
    public string MaddeNo { get; set; } = null!;
    public string Baslik { get; set; } = null!;
    public string Metin { get; set; } = null!;

    [ForeignKey("SurumId")]
    public virtual YonergeKuralSurumleri? Surum { get; set; }
}

public class BasvuruKuralKontrolleri
{
    [Key]
    public int KontrolId { get; set; }
    public int BasvuruId { get; set; }
    public int SurumId { get; set; }
    public string KuralKodu { get; set; } = null!;
    public string KuralAdi { get; set; } = null!;
    public string YonergeMaddesi { get; set; } = null!;
    public string BeklenenDeger { get; set; } = null!;
    public string OgrenciDegeri { get; set; } = null!;
    public bool GectiMi { get; set; }
    public DateTime KontrolTarihi { get; set; } = DateTime.Now;

    [ForeignKey("BasvuruId")]
    public virtual Basvurular? Basvuru { get; set; }
}

public class Protokoller
{
    [Key]
    public int ProtokolId { get; set; }
    public string ProgramTuru { get; set; } = null!;
    public int? KaynakBolumId { get; set; }
    public int? HedefBolumId { get; set; }
    public string ProtokolAdi { get; set; } = null!;
    public int SurumNo { get; set; } = 1;
    public DateTime? ProtokolTarihi { get; set; }
    public int HedefAkts { get; set; }
    public bool AktifMi { get; set; } = true;

    [ForeignKey("KaynakBolumId")]
    public virtual Bolumler? KaynakBolum { get; set; }
    [ForeignKey("HedefBolumId")]
    public virtual Bolumler? HedefBolum { get; set; }
    public virtual ICollection<ProtokolYuvalari> Yuvalar { get; set; } = new List<ProtokolYuvalari>();
}

public class ProtokolYuvalari
{
    [Key]
    public int YuvaId { get; set; }
    public int ProtokolId { get; set; }
    public int SiraNo { get; set; }
    public int? Yariyil { get; set; }
    public string YuvaTuru { get; set; } = "Zorunlu";
    public int? DersId { get; set; }
    public string YuvaBasligi { get; set; } = null!;
    public int GerekliAkts { get; set; }
    public int? DipnotNo { get; set; }
    public string? MuafiyetKaynakDersKodu { get; set; }
    public string? MuafiyetKaynakDersAdi { get; set; }
    public string? MuafiyetHedefDersKodu { get; set; }
    public string? MuafiyetAciklamasi { get; set; }
    public bool AktifMi { get; set; } = true;

    [ForeignKey("ProtokolId")]
    public virtual Protokoller? Protokol { get; set; }
    [ForeignKey("DersId")]
    public virtual Dersler? Ders { get; set; }
}

public class IslemKayitlari
{
    [Key]
    public int LogId { get; set; }
    public DateTime IslemTarihi { get; set; } = DateTime.Now;
    public string KullaniciAdi { get; set; } = null!;
    public string KullaniciRolu { get; set; } = null!;
    public string TabloAdi { get; set; } = null!;
    public string KayitId { get; set; } = null!;
    public string IslemTuru { get; set; } = null!;
    public string? EskiDeger { get; set; }
    public string? YeniDeger { get; set; }
    public string? Gerekce { get; set; }
    public string? IpAdresi { get; set; }
}