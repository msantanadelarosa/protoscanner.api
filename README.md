# ProtoScanner API

Backend único de ProtoScanner.

## Tecnología

- .NET 8
- ASP.NET Core Web API
- EF Core 8
- SQL Server / MSSQLLocalDB
- JWT
- Un solo proyecto ejecutable: `ProtoScanner.Api.csproj`

## Ejecutar

```powershell
dotnet restore
dotnet run
```

Swagger:

```text
http://localhost:5000/swagger
```

La base `ProtoScannerDev` se crea automáticamente en desarrollo.

## Integración SIGI-ITLA

Las operaciones importantes generan eventos en `integration_outbox`.
El proceso `OutboxWorker` publica esos eventos en:

```text
POST {InsightHub:BaseUrl}/api/ingest/ProtoScanner
```

Si SIGI-ITLA no está disponible, los eventos se reintentan sin interrumpir las operaciones de ProtoScanner.
