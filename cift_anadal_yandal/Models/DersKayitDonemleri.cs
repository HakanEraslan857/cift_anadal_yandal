using System;
using System.ComponentModel.DataAnnotations;

namespace cift_anadal_yandal.Models;

public class DersKayitDonemleri
{
    [Key]
    public int DonemId { get; set; }

    [Required]
    [MaxLength(50)]
    public string DonemAdi { get; set; } = null!;

    public DateTime BaslangicTarihi { get; set; }

    public DateTime BitisTarihi { get; set; }

    public bool AktifMi { get; set; } = true;

    [MaxLength(500)]
    public string? Aciklama { get; set; }

    [MaxLength(50)]
    public string? OlusturanKullanici { get; set; }

    public DateTime OlusturmaTarihi { get; set; }

    public DateTime? KapatmaTarihi { get; set; }
}