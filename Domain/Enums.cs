namespace ProtoScanner.Api.Domain;

public enum CaseStatus
{
    SolicitudRecibida,
    EvaluadoConsulta1,
    AutorizacionArs,
    Escaneado,
    DisenoCad,
    Impresion,
    PruebaSocket,
    SocketAprobado,
    Manufactura,
    Entregado,
    Seguimiento,
    Cerrado,
    Rechazado
}

public enum AptStatus { Pending, Apt, NotApt }
public enum AmputationSide { Left, Right, Bilateral }
public enum AmputationType { Transtibial, Transfemoral, Disarticulation, Partial, Other }

public enum AppointmentType
{
    Consulta1,
    Consulta2,
    Escaneo,
    PruebaSocket,
    Entrega,
    Seguimiento30,
    Seguimiento90,
    Seguimiento180,
    Seguimiento1A
}

public enum AppointmentStatus
{
    Programada,
    Confirmada,
    Presentado,
    Completada,
    Cancelada,
    NoShow
}

public enum InventoryMovementType
{
    Receipt,
    Issue,
    Reservation,
    Confirmation,
    Return,
    TransferOut,
    TransferIn,
    Adjustment
}

public enum PatientPartBatchStatus
{
    Reservado,
    Confirmado,
    Devuelto,
    Cancelado
}

public static class Roles
{
    public const string Admin = "admin";
    public const string Doctor = "doctor";
    public const string Assistant = "assistant";
    public const string Inventory = "inventory";
    public const string Technician3D = "technician_3d";
    public const string CadDesigner = "cad_designer";
    public const string ArsAuditor = "ars_auditor";

    public static readonly string[] All =
    [
        Admin, Doctor, Assistant, Inventory, Technician3D, CadDesigner, ArsAuditor
    ];
}
