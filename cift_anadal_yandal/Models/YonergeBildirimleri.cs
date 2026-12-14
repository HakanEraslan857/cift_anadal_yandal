using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace cift_anadal_yandal.Models;

[Table("YonergeBildirimleri")]
public class YonergeBildirimleri
{
    [Key]
    public int BildirimId { get; set; }

    [Required, StringLength(50)]
    public string KullaniciAdi { get; set; } = "";

    [Required, StringLength(30)]
    public string Rol { get; set; } = "";

    [Required, StringLength(50)]
    public string ProgramTuru { get; set; } = "";

    [Required, StringLength(200)]
    public string Baslik { get; set; } = "";

    [Required, StringLength(500)]
    public string Mesaj { get; set; } = "";

    public bool OkunduMu { get; set; }

    public DateTime OlusturmaTarihi { get; set; }

    public DateTime? OkunmaTarihi { get; set; }
}