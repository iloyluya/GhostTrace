namespace GhostTrace.Api.Services.Challenges;

public sealed record ChallengeTask(
    string Id,
    string Question,
    int Points,
    string AnswerFormat,
    string Hint,
    string Explanation,
    Func<string[]> AcceptedAnswers);

public sealed record ChallengeDefinition(
    string Id,
    string Title,
    string Codename,
    string Difficulty,
    string Category,
    int EstimatedMinutes,
    string Summary,
    string Briefing,
    string[] Objectives,
    string[] RecommendedTools,
    IReadOnlyList<ChallengeTask> Tasks)
{
    public int TotalPoints => Tasks.Sum(t => t.Points);
}

/// <summary>Kurgusal soruşturma senaryoları. Cevaplar yalnızca sunucuda tutulur.</summary>
public static class ChallengeCatalog
{
    public static readonly IReadOnlyList<ChallengeDefinition> All =
    [
        new("night-owl", "Gece Kuşu: SSH Sunucu İhlali", "OPERATION NIGHT OWL", "Kolay", "Linux / Kimlik doğrulama", 15,
            "Üretim web sunucusunda gece yarısı şüpheli SSH etkinliği. Saldırganı ve bıraktığı arka kapıyı bulun.",
            "3 Kasım sabahı web-prod-01 sunucusunun disk kullanımında açıklanamayan artış fark edildi. Sistem yöneticisi " +
            "gece saatlerinde kimsenin bağlanmadığını söylüyor. Size sunucunun auth.log dosyası ve /tmp dizininde bulunan gizli " +
            "bir betik teslim edildi. Görev: saldırının kaynağını, yöntemini ve kalıcılık mekanizmasını ortaya çıkarın.",
            ["Saldırganın IP adresini belirle", "Brute-force denemelerini say", "Ele geçirilen hesabı bul", "Kalıcılık için oluşturulan hesabı tespit et"],
            ["Log Investigation", "Timeline Reconstruction", "Binary File Inspector"],
            [
                new("attacker-ip", "Brute-force saldırısını gerçekleştiren IP adresi nedir?", 20, "IPv4 (ör. 203.0.113.5)",
                    "Log Investigation ekranında 'BRUTE_FORCE' bayrağına göre filtreleyin; En aktif IP'ler grafiğine bakın.",
                    "185.220.101.47 adresi 9 dakika içinde 37 başarısız deneme yaptı.",
                    () => [ChallengeArtifacts.NightOwlAttackerIp]),
                new("failed-count", "Saldırgan IP'sinden toplam kaç başarısız parola denemesi yapıldı?", 25, "Sayı",
                    "IP filtresine saldırgan adresini, olay türüne AUTH_FAILURE yazın; toplam kayıt sayısı cevaptır.",
                    "Olay türü AUTH_FAILURE + IP filtresi 37 kayıt döndürür.",
                    () => [ChallengeArtifacts.NightOwlFailedAttempts.ToString()]),
                new("compromised-user", "Saldırgan hangi kullanıcı hesabıyla başarılı şekilde oturum açtı?", 20, "Kullanıcı adı",
                    "COMPROMISE_SUSPECTED bayrağı, başarısız denemelerden sonra gelen başarılı girişi işaretler.",
                    "'backup' servis hesabı zayıf parolası nedeniyle ele geçirildi.",
                    () => ["backup"]),
                new("login-time", "Başarılı oturum açma saat kaçta gerçekleşti? (UTC)", 15, "SS:DD:ss (ör. 14:05:09)",
                    "Zaman çizelgesinde AUTH_SUCCESS olayını bulun.",
                    "Başarılı giriş 02:22:41 UTC'de; olağan dışı saat aralığında.",
                    () => ["02:22:41", "2:22:41"]),
                new("backdoor-user", "Saldırganın kalıcılık için oluşturduğu hesabın adı nedir?", 20, "Kullanıcı adı",
                    "ACCOUNT_CREATED bayrağına bakın veya .x.sh dosyasını hex/strings görünümünde inceleyin.",
                    "UID=0 ile 'sysupd' hesabı oluşturuldu — root yetkili arka kapı.",
                    () => ["sysupd"]),
            ]),

        new("silent-exfil", "Sessiz Sızıntı: Finans Verisi Kaçırma", "OPERATION SILENT EXFIL", "Orta", "Windows / İç tehdit", 20,
            "Finans departmanından gizli bütçe dosyaları sızdırıldı. İçerideki şüpheliyi ve gizleme yöntemini bulun.",
            "Q4 bütçe tablosu bir rakip firmanın elinde ortaya çıktı. FIN-WS-07 iş istasyonunun Windows Security günlüğü ve " +
            "bir çalışanın Pictures klasöründen alınan 'holiday_photo.jpg' dosyası incelemeye gönderildi. Dosya bir fotoğraf " +
            "görüntüleyicide açılamıyor. Görev: sızdırma işlemini adım adım yeniden kurun.",
            ["Mesai dışı oturumu bulun", "Gerçek dosya formatını imzadan doğrulayın", "Arşiv içeriğini çıkarmadan listeleyin", "İz gizleme girişimini tespit edin"],
            ["Log Investigation", "Binary File Inspector", "Digital Evidence Analyzer", "Timeline Reconstruction"],
            [
                new("insider", "Veriyi sızdıran kullanıcı hesabı hangisidir?", 20, "Kullanıcı adı",
                    "OFF_HOURS bayrağıyla filtreleyin; gece 23:47'de kim oturum açmış?",
                    "m.kaya gece 23:47'de uzak masaüstü ile oturum açıp finans dosyalarına erişti.",
                    () => ["m.kaya", "mkaya", "fin-ws-07\\m.kaya"]),
                new("real-format", "holiday_photo.jpg dosyasının gerçek formatı nedir?", 20, "Format adı",
                    "Binary File Inspector'da ilk 4 byte'a bakın: 50 4B 03 04 hangi formatın imzası?",
                    "Dosya 'PK\\x03\\x04' imzasıyla başlıyor: bir ZIP arşivi. Uzantı/imza uyuşmazlığı tespit edildi.",
                    () => ["zip", "zip archive", "zip arşivi", "pkzip"]),
                new("archive-count", "Arşivin içinde kaç dosya var?", 15, "Sayı",
                    "Delil detayında 'Yapı' bölümü ZIP girdilerini (çıkarmadan) listeler.",
                    "Arşivde Q4_budget.xlsx ve customers.csv olmak üzere 2 dosya var.",
                    () => ["2", "iki"]),
                new("clear-event", "Denetim günlüğünün temizlendiğini gösteren Windows Event ID nedir?", 20, "Sayı",
                    "LOG_CLEARED bayrağı kritik önemdedir.",
                    "Event ID 1102: 'The audit log was cleared' — klasik anti-forensic adım.",
                    () => ["1102"]),
                new("source-ip", "Şüpheli oturumun kaynak IP adresi nedir?", 15, "IPv4",
                    "m.kaya kullanıcısına filtreleyin.",
                    "Tüm gece etkinliği 10.10.4.22 adresinden geldi.",
                    () => ["10.10.4.22"]),
                new("tool", "Dosyaları arşivlemek için hangi program kullanıldı?", 10, "Program adı",
                    "Event ID 4688 (süreç oluşturma) kayıtlarına bakın.",
                    "7-Zip (7z.exe) ile ZIP oluşturulup .jpg uzantısıyla kaydedildi.",
                    () => ["7z.exe", "7z", "7-zip", "7zip"]),
            ]),

        new("broken-chain", "Kırık Zincir: Kurcalanmış Delil", "OPERATION BROKEN CHAIN", "Zor", "Bütünlük / Delil zinciri", 25,
            "Teslim edilen delillerden biri el konulduktan sonra değiştirilmiş. Hash'leri karşılaştırın ve gerçeği ortaya çıkarın.",
            "Sunucu odasına yetkisiz giriş soruşturmasında el koyan memur dosyaların SHA-256 değerlerini bir tutanağa yazdı. " +
            "Dosyalar laboratuvara ulaştığında bir personelin avukatı kart geçiş kayıtlarının müvekkilini akladığını iddia ediyor. " +
            "Görev: tutanaktaki hash'leri GhostTrace'in hesapladığı değerlerle karşılaştırın, değiştirilen dosyayı ve değişikliği bulun.",
            ["Tüm dosyaların SHA-256 değerini tutanakla karşılaştırın", "Değiştirilmiş dosyayı belirleyin", "Bağımsız kaynakla (kapı kontrol logu) çapraz doğrulama yapın"],
            ["Digital Evidence Analyzer", "Log Investigation", "Timeline Reconstruction", "Binary File Inspector"],
            [
                new("tampered-file", "Hangi dosyanın hash değeri tutanakla uyuşmuyor?", 25, "Dosya adı",
                    "custody_manifest.txt içindeki her satırı Evidence Analyzer'daki SHA-256 sütunuyla karşılaştırın.",
                    "badge_access.csv tutanaktaki hash ile uyuşmuyor; el konulduktan sonra değiştirilmiş.",
                    () => ["badge_access.csv"]),
                new("tampered-hash", "Değiştirilmiş dosyanın mevcut SHA-256 değerinin ilk 8 karakteri nedir?", 25, "8 hex karakter",
                    "Evidence Analyzer tablosunda SHA-256 sütununun başı.",
                    "Hash ön eki, dosyanın mevcut (değiştirilmiş) içeriğinden hesaplanır.",
                    () => [ChallengeArtifacts.BrokenChainTamperedHashPrefix]),
                new("badge-id", "Kaydı değiştirilen personelin kart (badge) numarası nedir?", 25, "E-XXXX",
                    "door_controller.log ile badge_access.csv'deki SERVER-ROOM girişlerini karşılaştırın.",
                    "E-1042 (Selin Aydın) sunucu odası girişi CSV'de 18:41 görünüyor, kapı kontrolcüsü 22:41 kaydetmiş.",
                    () => ["e-1042", "e1042", "1042"]),
                new("real-time", "Bu personel sunucu odasına gerçekte saat kaçta girdi?", 15, "SS:DD",
                    "Bağımsız kaynak: door_controller.log (Generic ISO log olarak içe aktarılır).",
                    "Gerçek giriş 22:41 — mesai sonrası; CSV'de 4 saat geriye çekilmiş.",
                    () => ["22:41", "22:41:09", "22:41:07"]),
                new("pdf-magic", "contract_signed.pdf dosyasının ilk 4 byte'ı (hex) nedir?", 10, "8 hex karakter (ör. 89504E47)",
                    "Binary File Inspector'da offset 0x00.",
                    "25 50 44 46 = '%PDF' — PDF imzası.",
                    () => ["25504446", "25 50 44 46"]),
            ]),

        new("web-shell", "Gölge Kabuk: Web Sunucusu Saldırısı", "OPERATION SHADOW SHELL", "Orta", "Web / Uygulama güvenliği", 20,
            "E-ticaret sitesinde dosya yükleme açığı üzerinden web shell yerleştirildi. Saldırı zincirini çıkarın.",
            "shop.example.test sunucusunda gece saatlerinde bilinmeyen bir PHP dosyası oluşturuldu. Apache erişim günlüğü " +
            "ve uploads dizininde bulunan dosyanın etkisizleştirilmiş kopyası size teslim edildi. Görev: keşiften komut " +
            "çalıştırmaya kadar saldırının tüm adımlarını belirleyin.",
            ["Keşif aracını tanımlayın", "Yükleme anını bulun", "Web shell üzerinden çalıştırılan komutları sıralayın"],
            ["Log Investigation", "Timeline Reconstruction", "Binary File Inspector"],
            [
                new("attacker-ip", "Saldırganın IP adresi nedir?", 20, "IPv4",
                    "WEB_ATTACK ve SCANNER bayraklı kayıtların kaynak IP'sine bakın.",
                    "45.155.205.233 önce tarama yaptı, ardından web shell'i kullandı.",
                    () => ["45.155.205.233"]),
                new("scanner", "Keşif aşamasında hangi tarama aracı kullanıldı?", 15, "Araç adı",
                    "SCANNER bayraklı kayıtların user-agent alanı.",
                    "User-Agent 'Nikto/2.5.0' — açık kaynak web zafiyet tarayıcısı.",
                    () => ["nikto", "nikto/2.5.0", "nikto 2.5.0"]),
                new("shell-name", "Yüklenen web shell dosyasının adı nedir?", 25, "Dosya adı",
                    "cmd= parametresi içeren istekler hangi dosyaya gidiyor?",
                    "/uploads/img_2291.php — resim adı taklidi yapan PHP dosyası.",
                    () => ["img_2291.php"]),
                new("first-cmd", "Web shell üzerinden çalıştırılan İLK komut nedir?", 20, "Komut",
                    "Zaman çizelgesinde cmd= içeren ilk isteği bulun.",
                    "İlk komut 'whoami' — klasik yetki keşfi.",
                    () => ["whoami"]),
                new("upload-time", "Web shell hangi saatte yüklendi? (UTC)", 20, "SS:DD:ss",
                    "POST /upload.php isteğini arayın.",
                    "POST /upload.php 01:14:22 UTC — web shell'in yüklendiği an.",
                    () => ["01:14:22", "1:14:22"]),
            ]),
    ];

    public static ChallengeDefinition? Find(string id) => All.FirstOrDefault(c => c.Id == id);

    /// <summary>Cevap normalizasyonu: kırpma, küçük harf, tırnak ve fazla boşluk temizliği.</summary>
    public static string Normalize(string? answer)
    {
        if (string.IsNullOrWhiteSpace(answer)) return "";
        var s = answer.Trim().Trim('"', '\'', '`', '.').ToLowerInvariant();
        s = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s;
    }

    public static bool IsCorrect(ChallengeTask task, string? answer)
    {
        var a = Normalize(answer);
        return a.Length > 0 && task.AcceptedAnswers().Any(x => Normalize(x) == a);
    }

    /// <summary>Puan: her yanlış deneme %20 düşürür (en az %40), ipucu %30 düşürür.</summary>
    public static int Score(int basePoints, int wrongAttempts, bool hintUsed)
    {
        var multiplier = Math.Max(0.4, 1.0 - 0.2 * wrongAttempts);
        if (hintUsed) multiplier *= 0.7;
        return (int)Math.Round(basePoints * multiplier, MidpointRounding.AwayFromZero);
    }
}
