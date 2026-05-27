using System.Net.Http.Json;
using Nyxn.Orchestrator.Models;

namespace Nyxn.Orchestrator.Services;

// ----------------------------------------------------------------------------
// OAuthTokenService — Gestión del ciclo de vida del Access Token
//
// RESPONSABILIDAD ÚNICA:
//   Obtener y renovar el token OAuth de forma transparente.
//   El resto del sistema nunca se preocupa por si el token está vencido
//   o si necesita renovarse; simplemente pide un token vigente.
//
// PATRÓN UTILIZADO: Cache + Lazy Refresh
//   - El token se cachea en memoria (_currentToken).
//   - Antes de cada uso se verifica IsValid con margen de 30 segundos.
//   - Si venció, se refresca automáticamente antes de retornarlo.
//
// THREAD SAFETY:
//   SemaphoreSlim(1,1) garantiza que solo un hilo refresque el token a la vez.
//   Si dos hilos detectan el token vencido simultáneamente, el segundo espera
//   a que el primero termine y reutiliza el token ya renovado.
// ----------------------------------------------------------------------------
public class OAuthTokenService
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _config;
    private readonly ILogger<OAuthTokenService> _logger;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    // Token cacheado en memoria, compartido entre todos los requests.
    private OAuthToken? _currentToken;

    public OAuthTokenService(
        IHttpClientFactory httpClientFactory,
        IConfiguration config,
        ILogger<OAuthTokenService> logger)
    {
        // HttpClient dedicado para el endpoint de autenticación.
        _httpClient = httpClientFactory.CreateClient("OAuthClient");
        _config = config;
        _logger = logger;
    }

    // Retorna siempre un token vigente; renueva automáticamente si es necesario.
    public async Task<string> GetValidAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        // Fast path: token en memoria y vigente, sin tomar lock.
        if (_currentToken?.IsValid == true)
            return _currentToken.AccessToken;

        await _refreshLock.WaitAsync(cancellationToken);
        try
        {
            // Double-check: otro hilo pudo haber renovado el token mientras esperábamos.
            if (_currentToken?.IsValid == true)
                return _currentToken.AccessToken;

            _logger.LogInformation("OAuth token is missing or expired. Refreshing...");
            _currentToken = await RequestNewTokenAsync(cancellationToken);
            _logger.LogInformation("OAuth token refreshed. Expires at: {expiresAt}", _currentToken.ExpiresAt);

            return _currentToken.AccessToken;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    // Fuerza una renovación real, útil cuando el servidor responde 401 por token revocado.
    public async Task<string> ForceRefreshAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        await _refreshLock.WaitAsync(cancellationToken);
        try
        {
            _logger.LogWarning("Forcing OAuth token refresh after unauthorized response...");
            _currentToken = await RequestNewTokenAsync(cancellationToken);
            return _currentToken.AccessToken;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    // Llama al endpoint de token con las credenciales client_credentials.
    private async Task<OAuthToken> RequestNewTokenAsync(CancellationToken cancellationToken)
    {
        var clientId = _config["OAuth:ClientId"];
        var clientSecret = _config["OAuth:ClientSecret"];
        var tokenUrl = _config["OAuth:TokenUrl"];

        if (string.IsNullOrWhiteSpace(clientId) ||
            string.IsNullOrWhiteSpace(clientSecret) ||
            string.IsNullOrWhiteSpace(tokenUrl))
        {
            throw new InvalidOperationException("OAuth configuration is incomplete.");
        }

        // Payload estándar OAuth 2.0 Client Credentials Grant.
        using var payload = new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("grant_type", "client_credentials"),
            new KeyValuePair<string, string>("client_id", clientId),
            new KeyValuePair<string, string>("client_secret", clientSecret),
        });

        using var response = await _httpClient.PostAsync(tokenUrl, payload, cancellationToken);
        response.EnsureSuccessStatusCode();

        var tokenResponse = await response.Content.ReadFromJsonAsync<OAuthTokenResponse>(cancellationToken)
            ?? throw new InvalidOperationException("Token server returned an empty response.");

        return new OAuthToken
        {
            AccessToken = tokenResponse.access_token,
            ExpiresAt = DateTime.UtcNow.AddSeconds(tokenResponse.expires_in)
        };
    }
}
