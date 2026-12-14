using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace cift_anadal_yandal.Models;

public partial class Ogrenciler
{
    [Key]
    public int OgrenciId { get; set; }

    [Display(Name ="Öğrenci Numarası")]
    public string OgrenciNo { get; set; } = null!;

    [Display(Name = "Ad")]
    public string Ad { get; set; } = null!;

    [Display(Name = "Soyad")]
    public string Soyad { get; set; } = null!;

    [Display(Name = "GANO")]
    public decimal GenelNotOrtalamasi { get; set; }

    [Display(Name = "Ana Bölüm ID")]
    public int? AnaBolumId { get; set; }


    public string? BasvuruTuru { get; set; }

    public bool BasvuruAcikMi { get; set; } = true;

    [Display(Name = "Ana Bölüm")]
    public virtual Bolumler? AnaBolum { get; set; }

    [Display(Name = "Mevcut Yarıyıl")]
    [Required(ErrorMessage = "Mevcut yarıyıl zorunludur.")]
    [Range(1, 12, ErrorMessage = "Mevcut yarıyıl 1 ile 12 arasında olmalıdır.")]
    public int MevcutYariyil { get; set; }

    [Display(Name = "Program Süresi (Yıl)")]
    [Required(ErrorMessage = "Program süresi zorunludur.")]
    [Range(2, 6, ErrorMessage = "Program süresi 2 ile 6 yıl arasında olmalıdır.")]
    public int ProgramSuresiYil { get; set; }
    public bool TumDerslerBasariliMi { get; set; }
    public decimal? BasariSirasiYuzde { get; set; }
    public bool TabanPuanSaglaniyorMu { get; set; }
    public bool AyniYandaldanKaydiSilindiMi { get; set; }
    public bool AktifMi { get; set; }
    public bool GeriyeDonukKayitMi { get; set; }
    public DateTime KayitTarihi { get; set; }

    public string ProgramDurumu { get; set; } = "Aktif";
    public int GnoAltinaDusmeSayisi { get; set; } = 0;
    public int UstUsteDersAlmamaDonemSayisi { get; set; } = 0;
    public decimal? YandalGno { get; set; }

    public virtual ICollection<Basvurular> Basvurulars { get; set; } = new List<Basvurular>();
}
