# GhostTrace: Dijital Adli Bilişim Platformu

Vaka bazlı çalışan bir **dijital adli bilişim (digital forensics)** platformu. Delil dosyaları
yüklenir, analiz edilir ve bulgular zaman çizelgesi ile rapora dönüştürülür.

## Neler var?

- **Vaka yönetimi:** Vakalar, deliller ve denetim (audit) kaydı
- **Delil analizi:** Dosya imzası ile gerçek tür tespiti, ikili (binary) yapı incelemesi, hash hesaplama
- **Log analizi:** Farklı log biçimlerinin ayrıştırılması ve anomali tespiti
- **Zaman çizelgesi:** Tüm bulguların kronolojik görünümü
- **Raporlama:** PDF rapor üretimi
- **Görevler (challenges):** Hazır adli bilişim vakaları (`samples/` klasöründe)
- **Güvenli depolama:** Yol doğrulama (path traversal koruması) ile dosya saklama, akış (streaming) ile yükleme
- **Canlı iş takibi (SignalR)** ve birim testleri

> `samples/` klasöründeki "zararlı" dosyalar tamamen **etkisizleştirilmiş kurgusal örneklerdir**. Yalnızca analiz alıştırması içindir.

## Teknolojiler

| Katman | Teknoloji |
|---|---|
| Backend | ASP.NET Core 8, EF Core, SQLite, SignalR |
| Frontend | React, TypeScript, Vite, Tailwind CSS, Recharts |
| Test | xUnit |

## Çalıştırma

Gereksinimler: .NET 8 SDK ve Node.js

```powershell
powershell -ExecutionPolicy Bypass -File .\start-dev.ps1
```

Ardından tarayıcıda **http://localhost:5173** adresini açın.

## Ekran görüntüleri

![](docs/ekran-1.png)
![](docs/ekran-2.png)
![](docs/ekran-3.png)
