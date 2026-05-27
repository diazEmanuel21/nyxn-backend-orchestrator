using System.Net;
using System.Net.Http.Headers;
using Nyxn.Orchestrator.Services;

namespace Nyxn.Orchestrator.Infrastructure;

// ----------------------------------------------------------------------------
// OAuthDelegatingHandler — Middleware de HttpClient para OAuth
//
// PATRÓN: DelegatingHandler
//
// CÓMO FUNCIONA:
//   HttpClient tiene una pipeline de handlers, igual que el middleware de
//   ASP.NET Core. Cada handler puede inspeccionar/modificar el request antes
//   de pasarlo al siguiente y también observar la response al volver.
//
//   Este handler intercepta las salidas del HttpClient asignado, obtiene un
//   token vigente e inyecta el header Authorization automáticamente, sin que
//   el código de negocio conozca los detalles de OAuth.
//
// VENTAJA:
//   - DataOrchestrationService no depende de OAuthTokenService.
//   - El refresco del token ocurre de forma transparente.
//   - Si cambia el proveedor OAuth, se modifica este handler y el token service.
// ----------------------------------------------------------------------------
public class OAuthDelegatingHandler : DelegatingHandler
{
    private readonly OAuthTokenService _tokenService;
    private readonly ILogger<OAuthDelegatingHandler> _logger;

    public OAuthDelegatingHandler(
        OAuthTokenService tokenService,
        ILogger<OAuthDelegatingHandler> logger)
    {
        _tokenService = tokenService;
        _logger = logger;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        // Se clona antes del primer envío porque HttpContent puede quedar consumido.
        using var retryRequest = await CloneRequestAsync(request, cancellationToken);

        var token = await _tokenService.GetValidAccessTokenAsync(cancellationToken);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        _logger.LogDebug("OAuth token injected into request to {url}", request.RequestUri);

        var response = await base.SendAsync(request, cancellationToken);

        if (response.StatusCode != HttpStatusCode.Unauthorized)
            return response;

        response.Dispose();
        _logger.LogWarning("Unauthorized response received. Refreshing token and retrying once...");

        var refreshedToken = await _tokenService.ForceRefreshAccessTokenAsync(cancellationToken);
        retryRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", refreshedToken);

        return await base.SendAsync(retryRequest, cancellationToken);
    }

    private static async Task<HttpRequestMessage> CloneRequestAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var clone = new HttpRequestMessage(request.Method, request.RequestUri)
        {
            Version = request.Version,
            VersionPolicy = request.VersionPolicy,
        };

        foreach (var header in request.Headers)
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);

        if (request.Content is null)
            return clone;

        var contentBytes = await request.Content.ReadAsByteArrayAsync(cancellationToken);
        clone.Content = new ByteArrayContent(contentBytes);

        foreach (var header in request.Content.Headers)
            clone.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);

        return clone;
    }
}
