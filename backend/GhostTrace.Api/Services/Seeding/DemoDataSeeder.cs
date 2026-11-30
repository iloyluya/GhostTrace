using GhostTrace.Api.Data;
using GhostTrace.Api.Dtos;
using GhostTrace.Api.Models;
using GhostTrace.Api.Options;
using GhostTrace.Api.Services.Audit;
using GhostTrace.Api.Services.Cases;
using GhostTrace.Api.Services.Challenges;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GhostTrace.Api.Services.Seeding;

/// <summary>
/// İlk çalıştırmada (veritabanında hiç vaka yoksa) ÖRNEK VERİ ile işaretli vakalar oluşturur.
/// Örnek dosyalar gerçek boru hattından geçirilir: hash'ler, imza analizi ve log ayrıştırma gerçektir.
/// </summary>
public sealed class DemoDataSeeder(
    IServiceScopeFactory scopes,
    IOptions<GhostTraceOptions> options,
    IAuditService audit,
    ILogger<DemoDataSeeder> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.SeedDemoData) return;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<GhostTraceDbContext>();
            if (await db.Cases.AnyAsync(stoppingToken)) return;

            audit.Info("seed", "Boş veritabanı: örnek (demo) vakalar oluşturuluyor…");
            var challenges = scope.ServiceProvider.GetRequiredService<ChallengeService>();
            var cases = scope.ServiceProvider.GetRequiredService<CaseService>();

            var c1 = await challenges.LoadIntoCaseAsync("night-owl", CaseStatus.InProgress, stoppingToken,
                "web-prod-01 SSH ihlali ve root yetkili arka kapı");
            await cases.AddNoteAsync(c1.Id, new NoteRequest
            {
                Author = "Demo Analist",
                Content = "[ÖRNEK] auth.log incelemesinde gece 02:13'ten itibaren tek IP'den yoğun başarısız SSH denemeleri görüldü. " +
                          "Brute-force sonrası 'backup' hesabıyla giriş yapılmış. .x.sh betiği hex görünümünde incelenecek."
            }, stoppingToken);

            var c2 = await challenges.LoadIntoCaseAsync("silent-exfil", CaseStatus.Open, stoppingToken,
                "Finans departmanı Q4 bütçe sızıntısı");
            await cases.AddNoteAsync(c2.Id, new NoteRequest
            {
                Author = "Demo Analist",
                Content = "[ÖRNEK] holiday_photo.jpg görüntüleyicide açılmıyor; imza analizi ZIP gösteriyor. Arşivde Q4_budget.xlsx bulunuyor."
            }, stoppingToken);

            var c3 = await challenges.LoadIntoCaseAsync("web-shell", CaseStatus.Closed, stoppingToken,
                "E-ticaret sitesi dosya yükleme açığı ve web shell");
            await cases.AddNoteAsync(c3.Id, new NoteRequest
            {
                Author = "Demo Analist",
                Content = "[ÖRNEK] upload.php uzantı kontrolü yapmıyordu. Yama uygulandı, img_2291.php kaldırıldı. Vaka kapatıldı."
            }, stoppingToken);

            audit.Info("seed", "3 örnek vaka hazır. Bunlar kurgusal verilerdir ve arayüzde 'ÖRNEK VERİ' olarak işaretlenir.");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            logger.LogError(ex, "Örnek veri oluşturulamadı");
            audit.Error("seed", $"Örnek veri oluşturulamadı: {ex.Message}");
        }
    }
}
