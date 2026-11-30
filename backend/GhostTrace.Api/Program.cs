using System.Text.Json.Serialization;
using GhostTrace.Api.Data;
using GhostTrace.Api.Infrastructure;
using GhostTrace.Api.Options;
using GhostTrace.Api.Realtime;
using GhostTrace.Api.Services.Audit;
using GhostTrace.Api.Services.Cases;
using GhostTrace.Api.Services.Challenges;
using GhostTrace.Api.Services.Dashboard;
using GhostTrace.Api.Services.Evidence;
using GhostTrace.Api.Services.Findings;
using GhostTrace.Api.Services.Jobs;
using GhostTrace.Api.Services.Logs;
using GhostTrace.Api.Services.Reports;
using GhostTrace.Api.Services.Seeding;
using GhostTrace.Api.Services.Storage;
using GhostTrace.Api.Services.Timeline;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// ------------------------------------------------------------------ YapÄ±landÄ±rma
builder.Services.Configure<GhostTraceOptions>(builder.Configuration.GetSection(GhostTraceOptions.Section));
var gt = builder.Configuration.GetSection(GhostTraceOptions.Section).Get<GhostTraceOptions>() ?? new GhostTraceOptions();
var workspaceRoot = WorkspacePaths.ResolveRoot(gt.WorkspaceRoot, builder.Environment.ContentRootPath);
Directory.CreateDirectory(workspaceRoot);

// Kestrel: gÃ¶vde sÄ±nÄ±rÄ± (dosya boyutu sÄ±nÄ±rÄ± ayrÄ±ca stream okunurken byte byte uygulanÄ±r)
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = gt.MaxUploadBytes + 1024 * 1024);

// ------------------------------------------------------------------ AltyapÄ±
builder.Services.AddDbContext<GhostTraceDbContext>(o =>
    o.UseSqlite($"Data Source={Path.Combine(workspaceRoot, "ghosttrace.db")};Cache=Shared"));

builder.Services.AddControllers().AddJsonOptions(o =>
{
    o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
});
builder.Services.AddSignalR().AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c => c.SwaggerDoc("v1", new() { Title = "GhostTrace API", Version = "v1" }));
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(gt.AllowedOrigins)
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()));

// ------------------------------------------------------------------ Servisler
builder.Services.AddSingleton<WorkspacePaths>();
builder.Services.AddSingleton<ISecureFileStore, SecureFileStore>();
builder.Services.AddSingleton<IRealtimeNotifier, RealtimeNotifier>();
builder.Services.AddSingleton<AuditService>();
builder.Services.AddSingleton<IAuditService>(sp => sp.GetRequiredService<AuditService>());
builder.Services.AddSingleton<JobRegistry>();
builder.Services.AddSingleton<AnalysisQueue>();

builder.Services.AddScoped<CaseService>();
builder.Services.AddScoped<EvidenceService>();
builder.Services.AddScoped<LogService>();
builder.Services.AddScoped<TimelineService>();
builder.Services.AddScoped<FindingsService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<ChallengeService>();
builder.Services.AddScoped<DashboardService>();

// Arka plan servisleri (sÄ±ra Ã¶nemlidir: Ã¶nce gÃ¼nlÃ¼k yazÄ±cÄ± ve analiz iÅŸÃ§isi)
builder.Services.AddHostedService<AuditWriterService>();
builder.Services.AddHostedService<AnalysisWorker>();
builder.Services.AddHostedService<DemoDataSeeder>();

var app = builder.Build();

// ------------------------------------------------------------------ VeritabanÄ±
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<GhostTraceDbContext>();
    db.Database.EnsureCreated();
    // WAL modu: eÅŸzamanlÄ± okuma + tek yazar senaryosunda kilitlenmeleri azaltÄ±r
    db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");

    // Uygulama beklenmedik ÅŸekilde kapanmÄ±ÅŸsa yarÄ±m kalan analizleri yeniden kuyruÄŸa al
    var queue = app.Services.GetRequiredService<AnalysisQueue>();
    var stuck = db.Evidence.Where(e => e.Status == GhostTrace.Api.Models.AnalysisStatus.Pending
                                       || e.Status == GhostTrace.Api.Models.AnalysisStatus.Analyzing).Select(e => e.Id).Take(400).ToList();
    foreach (var id in stuck) await queue.EnqueueAsync(id);

    // Ã–nceki oturumdan kalan yarÄ±m yÃ¼klemeleri (staging/*.part) temizle
    var staging = scope.ServiceProvider.GetRequiredService<WorkspacePaths>().GetAreaPath(StorageArea.Staging);
    foreach (var part in Directory.EnumerateFiles(staging, "*.part")) SecureFileStore.TryDeleteFile(part);
}

// ------------------------------------------------------------------ HTTP hattÄ±
app.UseMiddleware<ErrorHandlingMiddleware>();
app.Use(async (ctx, next) =>
{
    // Temel gÃ¼venlik baÅŸlÄ±klarÄ±
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "SAMEORIGIN"; // PDF önizleme iframe'i için
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next();
});

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors();

// Ãœretim derlemesi: frontend/dist â†’ wwwroot kopyalanÄ±rsa SPA buradan sunulur
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapControllers();
app.MapHub<ForensicsHub>("/hubs/forensics");
app.MapGet("/api/health", () => Results.Ok(new { status = "ok", time = DateTime.UtcNow }));
// Bilinmeyen /api yolları SPA'ya düşmesin; JSON 404 dönsün
app.MapFallback("/api/{**rest}", (HttpContext ctx) => Results.Problem(
    title: "Kayıt bulunamadı", detail: $"API uç noktası yok: {ctx.Request.Path}", statusCode: 404));
app.MapFallbackToFile("index.html");

app.Run();

/// <summary>Entegrasyon testleri iÃ§in eriÅŸilebilir Program sÄ±nÄ±fÄ±.</summary>
public partial class Program;

