using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ProtoScanner.Api.Data;

namespace ProtoScanner.Api.Services;

public class InsightHubOptions
{
    public string BaseUrl { get; set; } = string.Empty;
    public string AppName { get; set; } = "ProtoScanner";
    public string ApiKey { get; set; } = string.Empty;
}

public class OutboxWorker(IServiceProvider services, IHttpClientFactory clients, IConfiguration configuration, ILogger<OutboxWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await Dispatch(stoppingToken);
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }

    private async Task Dispatch(CancellationToken cancellationToken)
    {
        var options = configuration.GetSection("InsightHub").Get<InsightHubOptions>() ?? new();
        if (string.IsNullOrWhiteSpace(options.BaseUrl) || string.IsNullOrWhiteSpace(options.ApiKey)) return;

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var events = await db.IntegrationOutbox
            .Where(x => x.ProcessedAt == null && x.NextAttemptAt <= DateTime.UtcNow)
            .OrderBy(x => x.OccurredAt)
            .Take(25)
            .ToListAsync(cancellationToken);

        var client = clients.CreateClient();
        foreach (var item in events)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post,
                    $"{options.BaseUrl.TrimEnd('/')}/api/ingest/{options.AppName}");
                request.Headers.Add("X-Api-Key", options.ApiKey);
                request.Content = JsonContent.Create(new
                {
                    dataType = item.EventType,
                    payload = JsonSerializer.Deserialize<object>(item.PayloadJson)
                });
                var response = await client.SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    var body = await response.Content.ReadAsStringAsync(cancellationToken);
                    throw new HttpRequestException($"ITLA Insight Hub respondió {(int)response.StatusCode} {response.ReasonPhrase}: {body}");
                }
                response.EnsureSuccessStatusCode();
                item.ProcessedAt = DateTime.UtcNow;
                item.LastError = null;
            }
            catch (Exception exception)
            {
                item.Attempts++;
                item.LastError = exception.Message[..Math.Min(exception.Message.Length, 1000)];
                item.NextAttemptAt = DateTime.UtcNow.AddSeconds(Math.Min(3600, Math.Pow(2, Math.Min(item.Attempts, 10))));
                logger.LogWarning(exception, "No se pudo publicar el evento {EventId}.", item.EventId);
            }
        }
        await db.SaveChangesAsync(cancellationToken);
    }
}
