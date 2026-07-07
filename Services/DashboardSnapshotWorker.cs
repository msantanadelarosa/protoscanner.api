using ProtoScanner.Api.Data;

namespace ProtoScanner.Api.Services;

public class DashboardSnapshotWorker(IServiceProvider services, ILogger<DashboardSnapshotWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Publish(stoppingToken);

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        while (!stoppingToken.IsCancellationRequested && await timer.WaitForNextTickAsync(stoppingToken))
        {
            await Publish(stoppingToken);
        }
    }

    private async Task Publish(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = services.CreateScope();
            var snapshot = scope.ServiceProvider.GetRequiredService<ProtoScannerSnapshotService>();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await snapshot.QueueDashboardSnapshotAsync(cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Snapshot de ProtoScanner encolado para ITLA Insight Hub.");
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "No se pudo encolar el snapshot de ProtoScanner.");
        }
    }
}
