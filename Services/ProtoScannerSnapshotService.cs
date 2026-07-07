using Microsoft.EntityFrameworkCore;
using ProtoScanner.Api.Data;
using ProtoScanner.Api.Domain;

namespace ProtoScanner.Api.Services;

public class ProtoScannerSnapshotService(AppDbContext db, IntegrationService integration)
{
    public async Task QueueDashboardSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var data = new
        {
            siteCode = "all",
            patients = await db.Patients.CountAsync(cancellationToken),
            activeCases = await db.Patients.CountAsync(x => x.CaseStatus != CaseStatus.Cerrado && x.CaseStatus != CaseStatus.Rechazado, cancellationToken),
            appointments = await db.Appointments.CountAsync(cancellationToken),
            completedAppointments = await db.Appointments.CountAsync(x => x.Status == AppointmentStatus.Completada, cancellationToken),
            scans = await db.Scans.CountAsync(cancellationToken),
            delivered = await db.Patients.CountAsync(x => x.CaseStatus == CaseStatus.Entregado || x.CaseStatus == CaseStatus.Seguimiento || x.CaseStatus == CaseStatus.Cerrado, cancellationToken)
        };

        integration.Queue("dashboard.snapshot.daily", data);
    }
}
