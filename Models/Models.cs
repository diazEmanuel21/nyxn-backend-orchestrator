namespace Nyxn.Orchestrator.Models;

// Representa una operación logística leída desde la base de datos.
public class LogisticsOperation
{
    public long OperationId { get; set; }
    public int ClientId { get; set; }
    public string OperationType { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime OperationDate { get; set; }
    public string? Reference { get; set; }
}

// Resultado del despacho de un lote de operaciones al servicio externo.
public class DispatchResult
{
    public long OperationId { get; set; }
    public bool Succeeded { get; set; }
    public string? Error { get; set; }
    public DateTime ProcessedAt { get; set; } = DateTime.UtcNow;
}

// Token OAuth con su tiempo de expiración.
public class OAuthToken
{
    public string AccessToken { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }

    // Margen de 30 segundos para renovar antes de que expire realmente.
    public bool IsValid => DateTime.UtcNow < ExpiresAt.AddSeconds(-30);
}

// Respuesta estándar del endpoint de token OAuth.
public class OAuthTokenResponse
{
    public string access_token { get; set; } = string.Empty;
    public int expires_in { get; set; }
    public string token_type { get; set; } = string.Empty;
}
