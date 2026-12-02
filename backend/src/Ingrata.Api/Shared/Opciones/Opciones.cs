namespace Ingrata.Api.Shared.Opciones;

public sealed class JwtOptions
{
    public const string Seccion = "Jwt";
    public string Key { get; set; } = "";
    public int ExpireMinutes { get; set; } = 30;
    public int RefreshExpireDays { get; set; } = 7;
    public string Issuer { get; set; } = "InventarioIngrata";
    public string Audience { get; set; } = "InventarioIngrata";
}

public sealed class AppOptions
{
    public const string Seccion = "App";
    public string TimeZone { get; set; } = "America/Mexico_City";
    public bool PermitirMermaAlmacenista { get; set; } = true;

    /// <summary>Intentos fallidos de login permitidos por identificador+IP antes de responder 429.</summary>
    public int LoginMaxIntentos { get; set; } = 5;

    /// <summary>Duracion de la ventana de intentos fallidos, en minutos.</summary>
    public int LoginVentanaMinutos { get; set; } = 5;

    /// <summary>Capacidad maxima del canal acotado de telemetria (eventos en cola).</summary>
    public int TelemetriaColaCapacidad { get; set; } = 1000;

    /// <summary>Incrementos por tarea en la demo de concurrencia.</summary>
    public int DemoIncrementos { get; set; } = 100;

    /// <summary>Tareas concurrentes en la demo de concurrencia.</summary>
    public int DemoTareas { get; set; } = 20;

    /// <summary>Limite de tareas simultaneas en la fase acotada de la demo de concurrencia.</summary>
    public int DemoConcurrenciaMaxima { get; set; } = 4;
}
