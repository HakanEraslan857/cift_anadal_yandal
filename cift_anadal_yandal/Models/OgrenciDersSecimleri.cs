using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace cift_anadal_yandal.Models;

public partial class OgrenciDersSecimleri
{
    [Key]
    public int SecimId { get; set; }
    public int OgrenciId { get; set; }
    public int DersId { get; set; }
    public DateTime? SecimTarihi { get; set; }
    public string? Durum { get; set; }

    [ForeignKey("OgrenciId")]
    public virtual Ogrenciler? Ogrenci { get; set; }

    [ForeignKey("DersId")]
    public virtual Dersler? Ders { get; set; }

    public int? ProtokolId { get; set; }
    public int? YuvaId { get; set; }
    public int DenemeNo { get; set; }
    public string DonemAdi { get; set; } = string.Empty;
    public string AkademikDurum { get; set; } = string.Empty;
    public string? MuafiyetKanitNotu { get; set; }
    public string? Gerekce { get; set; }
    public bool KilitliMi { get; set; }
    public bool GeriyeDonukMu { get; set; }
    public string? IslemYapan { get; set; }
    public DateTime? SonGuncellemeTarihi { get; set; }

    [ForeignKey("YuvaId")]
    public virtual ProtokolYuvalari? Yuva { get; set; }


}