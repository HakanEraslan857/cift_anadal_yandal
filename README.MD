# Çift Anadal ve Yandal Başvuru ve Süreç Yönetim Otomasyonu (`cift_anadal_yandal`)

Üniversite bünyesinde öğrencilerin **Çift Anadal Programı (ÇAP)** ve **Yandal** başvurularını, senato yönergesi kurallarına göre otomatik uygunluk denetimlerini, dönem içi ders seçimlerini, AKTS/protokol takibini, belge taleplerini, dönem sonu akademik durum değerlendirmelerini ve kurul kararlarını rol tabanlı olarak yöneten web tabanlı otomasyon sistemidir.

---

## 1. Sistem Mimarisi

Uygulama, **ASP.NET Core 10.0 (`net10.0`) MVC** mimarisi üzerinde katmanlı olarak geliştirilmiştir ve veri erişim katmanında **Entity Framework Core** ile **Microsoft SQL Server** kullanmaktadır.

### Katmanlar ve Bileşenler
* **Sunum Katmanı (`Controllers/` & `Views/`):** Razor View Engine tabanlı kullanıcı arayüzü; sol navigasyon menüsü üzerinden rol bazlı ekran yönlendirmesi, CSV toplu öğrenci aktarımı ve rapor dışa aktarma işlemlerini yürütür.
* **İş Mantığı ve Güvenlik Servisleri (`Services/`):**
  * **`YonergeKontrolServisi`:** Sürümlü yönerge kurallarına göre öğrencinin GANO, mevcut yarıyıl, başarı sırası yüzdeliği, taban puan ve ön koşul durumlarını otomatik denetler; her kuralın sonucunu başvuru bazında kayıt altına alır.
  * **`DosyaGuvenlikServisi`:** Öğrencilerin yüklediği PDF belgelerinde uzantı, MIME türü, dosya boyutu ve içerik imzası (magic bytes) doğrulaması yapar.
  * **`IslemKaydiServisi`:** Şifre değişiklikleri, başvuru değerlendirmeleri, ders seçimi/kilitleme, yönerge güncellemeleri ve kurul kararları gibi kritik işlemlerin tamamını kullanıcı adı, rol, IP adresi, eski/yeni JSON durumu ve gerekçe bilgisiyle denetim günlüğüne kaydeder.
  * **`KararUyariServisi`:** Öğrencilerin GANO düşüş sayısı, üst üste ders almama dönemi ve dönem sonu transkript durumlarına göre otomatik akademik uyarı ve program ilişik kesme kontrollerini hesaplar.
  * **`GirisDogrulama`:** Kullanıcı adı, 9 haneli öğrenci numarası ve şifre karmaşıklığı kurallarını merkezi olarak doğrular.
* **Veri Erişim Katmanı (`Models/CiftAnadalYandalDbContext.cs`):** 20 ilişkisel tabloyu ve veritabanı düzeyindeki bütünlük kurallarını yönetir.

### Kullanıcı Rolleri
1. **Öğrenci (`Ogrenci`):** Yönerge şartlarını görüntüleme, ÇAP/Yandal başvurusu oluşturma, istenen PDF belgeleri yükleme, aktif dönemlerde protokol uyumlu ders seçimi yapma ve başvuru/program durumunu takip etme.
2. **Koordinatör (`Koordinator`):** Bölümler, dersler, protokol yuvaları, yönerge kural sürümleri, kayıt dönemleri, toplu CSV öğrenci aktarımı, kullanıcı şifre yönetimi ve denetim kayıtlarını yönetme; başvuruların yönerge ön kontrolünü tamamlama.
3. **Bölüm Başkanı (`BolumBaskani`):** Koordinatör kontrolünden geçen başvuruları nihai olarak onaylama/reddetme, akademik kurul kararlarını kaydetme ve bölüm bazlı süreçleri izleme.

---

## 2. Veri Modeli

Veritabanı (`CAP_Yandal_BasvuruDb`) 4 ana modül altında toplanan **20 tablodan** oluşmaktadır:

| Modül | Tablo Adı | Açıklama ve Temel İlişkiler |
| :--- | :--- | :--- |
| **Kullanıcı & Akademik Yapı** | `Kullanicilar` | Sistem kullanıcıları (`KullaniciID`, benzersiz `KullaniciAdi`, PBKDF2 hashli `Sifre`, `Rol`). |
| | `Bolumler` | Fakülte, bölüm adı, ÇAP ve Yandal kontenjan bilgileri. |
| | `Ogrenciler` | Öğrenci numarası (`OgrenciNo`), ad-soyad, GANO, ana bölüm (`AnaBolumID`), mevcut yarıyıl, başarı sırası ve program durumu. |
| | `Dersler` | Ders kodu, ders adı, AKTS değeri, yarıyıl ve seçmeli/zorunlu bilgisi. |
| **Başvuru & Yönerge Motoru** | `Basvurular` | Öğrenci (`OgrenciID`) ve hedef bölüm (`HedefBolumID`) ilişkili ÇAP/Yandal başvuruları ve durumları. |
| | `YonergeKuralSurumleri` | Senato karar tarih ve numarasına bağlı sürümlü yönerge tanımları. |
| | `YonergeKurallari` | Sürüme bağlı sayısal eşik kuralları (asgari GANO, yarıyıl aralığı, başarı sırası vb.). |
| | `YonergeMaddeleri` | Yönerge metin maddeleri ve sıralaması. |
| | `BasvuruKuralKontrolleri` | Her başvurunun ilgili yönerge sürümündeki her bir kuraldan geçip geçmediğinin denetim sonucu. |
| | `YonergeBildirimleri` | Yönerge güncellemelerine ilişkin sistem bildirimleri. |
| **Ders Seçimi & Protokol** | `Protokoller` | Kaynak ve hedef bölümler arasındaki ÇAP/Yandal müfredat protokolleri ve hedef AKTS değeri. |
| | `ProtokolYuvalari` | Protokol kapsamındaki zorunlu/seçmeli ders yuvaları, gerekli AKTS ve muafiyet eşleştirmeleri. |
| | `OgrenciDersSecimleri` | Öğrencilerin dönem bazlı seçtiği dersler, deneme sayıları ve kilitleme durumları. |
| | `DersKayitDonemleri` | Akademik yıl ve dönem bazında ders seçimi başlangıç/bitiş takvimi. |
| **Belge, Karar & Denetim** | `Belgeler` | Yüklenen transkript/belge kayıtları ve dosya meta verileri. |
| | `BelgeTalepleri` | Koordinatör/yönetim tarafından öğrenciden talep edilen ek belgeler. |
| | `DonemSonuTranskriptDonemleri` | Dönem sonu transkript kontrol dönemleri. |
| | `ProgramKararlari` | Akademik kurul ve yönetim kararları. |
| | `Mesajlar` | Sistem içi süreç bilgilendirme ve iletişim kayıtları. |
| | `IslemKayitlari` | Değiştirilemez denetim günlüğü (kullanıcı, rol, tablo, kayıt ID, eski/yeni değer, gerekçe, IP). |

### Veritabanı Bütünlük Tetikleyicileri (Triggers)
Kritik kayıtların geriye dönük silinmesini veya değiştirilmesini engellemek amacıyla SQL Server düzeyinde 4 koruma tetikleyicisi tanımlanmıştır:
* `TR_IslemKayitlari_Degistirilemez`
* `TR_Belgeler_Silinemez`
* `TR_Mesajlar_Silinemez`
* `TR_ProgramKararlari_Silinemez`

---

## 3. Alınan Güvenlik Önlemleri

* **Kimlik Doğrulama ve Parola Güvenliği:** Parolalar `Microsoft.AspNetCore.Identity.PasswordHasher` (PBKDF2) ile tuzlanarak (salted hash) saklanır; düz metin parola veritabanına veya denetim kayıtlarına kesinlikle yazılmaz.
* **Oturum Çerezi (Cookie) Sertleştirme:** Oturum çerezleri `HttpOnly`, `SameSite=Lax`, 30 dakikalık kayan oturum süresi (`SlidingExpiration`) ve HTTPS ortamlarında `SecurePolicy=Always` ile yapılandırılmıştır.
* **Brute-Force (Kaba Kuvvet) Koruması:** Giriş uç noktasında (`/Kullanicilar/Login`) IP bazlı sabit pencereli hız sınırlama (`FixedWindowRateLimiter` — dakikada en fazla 5 deneme, aşımında `HTTP 429`) uygulanır. Ters vekil (reverse proxy / Azure App Service) arkasında gerçek istemci IP'si `ForwardedHeadersOptions` ile doğrulanır.
* **Rol Tabanlı Yetkilendirme (RBAC):** Tüm denetleyici ve eylemler `[Authorize(Roles = "Ogrenci / Koordinator / BolumBaskani")]` nitelikleriyle korunur; yetkisiz erişimler `/Kullanicilar/AccessDenied` sayfasına yönlendirilir.
* **Enjeksiyon, XSS, CSRF ve Clickjacking Korumaları:**
  * Tüm veritabanı sorguları Entity Framework Core parametreli sorguları ile çalıştırılarak **SQL Injection** engellenir; giriş alanlarında ek karakter ve uzunluk ön kontrolleri (`GirisDogrulama`) uygulanır.
  * Tüm `POST` ve `Logout` formlarında `[ValidateAntiForgeryToken]` ile **CSRF** koruması sağlanır.
  * HTTP yanıtlarına `Content-Security-Policy`, `X-Frame-Options: DENY`, `X-Content-Type-Options: nosniff` ve `Referrer-Policy` güvenlik başlıkları eklenir.
* **Dosya Yükleme Güvenliği:** Yalnızca geçerli PDF imzasına sahip dosyalar kabul edilir; yüklenen dosyalar tahmin edilemeyen isimlerle saklanır.
* **Gizli Anahtar Yönetimi:** Veritabanı bağlantı dizeleri kaynak kod içinde tutulmaz; ortam değişkenleri (`ConnectionStrings__CiftAnadalYandalDbContext`) üzerinden sağlanır.

---

## 4. Yapılan Testler

### 4.1. Fonksiyonel Süreç Testleri
* **Kimlik Doğrulama ve Rol Yönlendirme:** Öğrenci, Koordinatör ve Bölüm Başkanı rolleriyle oturum açma, rol uyumsuzluğunda giriş engelleme ve şifre güncelleme akışları doğrulandı.
* **Başvuru ve Otomatik Yönerge Kontrolü:** Öğrenci tarafından ÇAP/Yandal başvurusu oluşturulması, PDF transkript yüklenmesi ve `YonergeKontrolServisi` tarafından GANO/yarıyıl/başarı sırası kurallarının otomatik hesaplanması test edildi.
* **Onay ve Kurul Kararı Akışı:** Koordinatör ön değerlendirmesi sonrasında Bölüm Başkanı ekranından başvurunun onaylanması/reddedilmesi ve `IslemKayitlari` tablosuna değiştirilemez kayıt düşmesi doğrulandı.
* **Ders Seçimi ve AKTS Kontrolü:** Aktif kayıt döneminde protokol yuvalarına göre ders ekleme, muafiyet/AKTS toplamlarının hesaplanması ve seçim kilitleme senaryoları test edildi.
* **Toplu Veri İşlemleri:** Koordinatör panelinden CSV formatında toplu öğrenci aktarımı ve rapor dışa aktarma işlemleri doğrulandı.

### 4.2. Güvenlik Testleri

Uygulama hem tarayıcı (DevTools / manuel manipülasyon) hem de PowerShell (`Invoke-WebRequest`) istekleri üzerinden aşağıdaki güvenlik senaryolarına karşı test edilmiştir:

**Brute-Force / Hız Sınırlama (Rate Limiting)** | PowerShell ve tarayıcı üzerinden aynı IP adresiyle `/Kullanicilar/Login` uç noktasına 1 dakika içinde 5'ten fazla hatalı giriş isteği gönderildi. | 6. denemeden itibaren `FixedWindowRateLimiter` devreye girdi ve `HTTP 429 Too Many Requests` yanıtı döndü. |

**Kullanıcı Adı / Rol Sızdırma (User Enumeration)** | Var olan kullanıcı adı + yanlış şifre, var olmayan kullanıcı adı ve yanlış rol kombinasyonları denendi. | Tüm senaryolarda aynı genel hata mesajı döndü; sistemde hangi kullanıcıların veya rollerin kayıtlı olduğu sızdırılmadı. |

**SQL Injection (SQLi)** | Giriş ve arama formlarına `' OR 1=1 --`, `'; DROP TABLE Kullanicilar;--` gibi enjeksiyon ifadeleri gönderildi. | `GirisDogrulama` karakter/kalıp ön kontrolü ve EF Core parametreli sorguları sayesinde tüm enjeksiyon denemeleri engellendi. |

**XSS (Cross-Site Scripting)** | Form ve metin alanlarına `<script>alert(1)</script>` benzeri zararlı betikler girildi. | Razor'ın otomatik HTML encoding mekanizması ve `Content-Security-Policy` başlığı sayesinde betikler çalıştırılmadı, düz metin olarak işlendi. |

**CSRF ve Logout CSRF** | PowerShell üzerinden `__RequestVerificationToken` olmadan `POST` istekleri (giriş, veri güncelleme ve `POST /Kullanicilar/Logout`) gönderildi. | `[ValidateAntiForgeryToken]` koruması nedeniyle tokensız tüm `POST` istekleri `HTTP 400 Bad Request` ile reddedildi. |

**Overposting (Mass Assignment)** | Tarayıcı DevTools ve PowerShell ile form isteklerine yetkisiz/ekstra alanlar (`Rol`, `Durum`, `BasvuruId` vb.) eklenerek gönderildi. | Controller tarafındaki açık alan bağlama ve doğrulama kontrolleri sayesinde yetkisiz alanların veritabanına yazılması engellendi. |

**Rol Yetkilendirme (RBAC) ve IDOR** | Oturumsuz korumalı URL erişimi, Öğrenci oturumuyla Koordinatör/Bölüm Başkanı ekranlarına (`/Kullanicilar/SifreYonetimi` vb.) doğrudan erişim ve başka öğrenciye ait kayıt ID'leriyle erişim denendi. | Oturumsuz istekler `/Kullanicilar/Login` sayfasına, yetkisiz rol denemeleri `/Kullanicilar/AccessDenied` sayfasına yönlendirildi; başka öğrenci kayıtlarına erişim engellendi. |

**Parola Politikası** | 64 karakterden uzun şifreler, 50 karakterden uzun kullanıcı adları, zayıf/kullanıcı adı içeren şifreler gönderildi. | Veritabanına ve `PasswordHasher`'a ulaşmadan ön kontrolden reddedildi; şifre değişikliklerinde karmaşıklık kuralları zorunlu tutuldu ve loglara düz metin şifre yazılmadığı  doğrulandı. |

**Dosya Yükleme Güvenliği (PDF Doğrulama)** | `.exe`, `.html` dosyaları ile uzantısı `.pdf` olarak değiştirilmiş sahte metin dosyaları ve boyut sınırını aşan dosyalar yüklendi. | `DosyaGuvenlikServisi` (dosya imzası / magic bytes, MIME türü ve boyut kontrolü) geçersiz dosyaları reddetti. |

**Veritabanı Bütünlük Tetikleyicileri (Triggers)** | `IslemKayitlari`, `Belgeler`, `Mesajlar` ve `ProgramKararlari` tablolarında `DELETE` / `UPDATE` işlemleri denendi. | SQL Server tetikleyicileri (`TR_IslemKayitlari_Degistirilemez`, `TR_Belgeler_Silinemez`, `TR_Mesajlar_Silinemez`, `TR_ProgramKararlari_Silinemez`) işlemleri geri alarak (rollback) kayıt bütünlüğünü korudu. |
---

### 4.3. Temiz Ortam Docker Kurulum ve Çalışma Testleri
* Mevcut tüm konteyner ve kalıcı veri birimleri (`docker compose down -v`) silinerek tamamen sıfır bir ortam oluşturuldu.
* `docker compose up --build` komutu ile çok aşamalı (`multi-stage`) uygulama imajının derlenmesi, SQL Server 2022 konteynerinin sağlık kontrolünden geçmesi, `db-init` servisinin veritabanı şemasını, başlangıç verilerini ve trigger'ları otomatik yüklemesi ve web uygulamasının `8080` portunda ayağa kalkması doğrulandı.
* Temiz kurulum üzerinde 3 farklı test hesabı ile oturum açılarak veri listeleme, başvuru ve belge yükleme akışları uçtan uca test edildi.


## 5. Kurulum ve Çalıştırma Adımları

### Yöntem 1: Docker ile Tek Komutta Kurulum

**Gereksinimler:** Docker Desktop (veya Docker Engine + Docker Compose)

1. Depoyu klonlayın ve proje ana dizinine geçin:
   ```bash
   git clone <REPO_URL>
   cd cift_anadal_yandal
   ```
2. Uygulama ve SQL Server veritabanı konteynerlerini sıfırdan derleyip başlatın:
   ```bash
   docker compose up --build
   ```
   *(Arka planda çalıştırmak için `docker compose up --build -d` kullanabilirsiniz.)*
3. Kurulum sırasında:
   * `cap_yandal_db` (SQL Server 2022) ayağa kalkar ve sağlık kontrolünden geçer.
   * `cap_yandal_db_init` konteyneri `db-init/init.sql` betiğini çalıştırarak tabloları, tetikleyicileri ve test verilerini otomatik oluşturur.
   * `cap_yandal_web` (ASP.NET Core 10.0) başlatılır.
4. Terminalde `Now listening on: http://[::]:8080` mesajını gördükten sonra tarayıcınızdan aşağıdaki adrese gidin:
   ```text
   http://localhost:8080
   ```
5. Ortamı durdurmak için `docker compose down`, veritabanı ve yüklenen dosyalar dahil tamamen sıfırlamak için `docker compose down -v` komutunu kullanabilirsiniz.

### Yöntem 2: Yerel Geliştirme Ortamında Çalıştırma (.NET 10 SDK + SQL Server)

**Gereksinimler:** .NET 10.0 SDK ve SQL Server 2019/2022 (veya SQL Server Express)

1. `db-init/init.sql` dosyasını SQL Server üzerinde `CAP_Yandal_BasvuruDb` veritabanında çalıştırın.
2. Bağlantı dizesini ortam değişkeni veya `appsettings.Development.json` üzerinden tanımlayın:
   ```bash
   dotnet user-secrets set "ConnectionStrings:CiftAnadalYandalDbContext" "Server=localhost;Database=CAP_Yandal_BasvuruDb;Trusted_Connection=True;TrustServerCertificate=True;" --project cift_anadal_yandal/cift_anadal_yandal.csproj
   ```
3. Uygulamayı çalıştırın:
   ```bash
   dotnet run --project cift_anadal_yandal/cift_anadal_yandal.csproj
   ```

---

## 6. Test Hesapları

Temiz Docker kurulumu ve canlı ortam üzerinde doğrudan test edilebilecek kullanıcı hesapları:

| Rol | Giriş Ekranı Rol Seçimi | Kullanıcı Adı | Şifre |
| :--- | :--- | :--- | :--- |
| **Koordinatör** | `Koordinator` | `koordinator1` | `Sa123456` |
| **Bölüm Başkanı** | `BolumBaskani` | `baskan1` | `Sa123456` |
| **Öğrenci** | `Ogrenci` | `223301001` | `Sa123456` |