using Nyxn.Orchestrator.Infrastructure;
using Nyxn.Orchestrator.Repositories;
using Nyxn.Orchestrator.Services;

var builder = WebApplication.CreateBuilder(args);

// Logging explícito para evitar que el host intente escribir en Windows Event Log
// cuando la app se ejecuta sin permisos administrativos.
builder.Logging.ClearProviders();
builder.Logging.AddConsole();

builder.Services.AddControllers();

// ----------------------------------------------------------------------------
// Registro de OAuthTokenService
//
// Singleton: el token cacheado debe compartirse entre todos los requests.
// Si fuera Scoped o Transient, cada request pediría un token nuevo al servidor
// OAuth, lo cual sería ineficiente y podría activar rate limiting.
// ----------------------------------------------------------------------------
builder.Services.AddSingleton<OAuthTokenService>();

// ----------------------------------------------------------------------------
// Registro de OAuthDelegatingHandler
//
// Debe ser Transient cuando se usa con IHttpClientFactory. El factory gestiona
// internamente el ciclo de vida de los handlers y evita problemas de DNS stale.
// ----------------------------------------------------------------------------
builder.Services.AddTransient<OAuthDelegatingHandler>();

// ----------------------------------------------------------------------------
// HttpClient para el servicio externo REST con OAuth automático.
//
// Cada request que salga por "ExternalApiClient" pasa por OAuthDelegatingHandler,
// que inyecta el token Bearer sin acoplar el código de negocio a OAuth.
//
// Recomendaciones de producción:
//   - Retry policy con backoff exponencial.
//   - Circuit breaker si el servicio externo está caído.
//   - Timeout por request.
// ----------------------------------------------------------------------------
builder.Services.AddHttpClient("ExternalApiClient", client =>
{
    client.BaseAddress = new Uri(
        builder.Configuration["ExternalApi:BaseUrl"]
        ?? throw new InvalidOperationException("External API base URL is not configured."));
    client.Timeout = TimeSpan.FromSeconds(30);
    client.DefaultRequestHeaders.Add("Accept", "application/json");
})
.AddHttpMessageHandler<OAuthDelegatingHandler>();

// ----------------------------------------------------------------------------
// HttpClient dedicado para el endpoint de tokens OAuth.
//
// Se mantiene separado del ExternalApiClient para evitar que el handler intente
// pedir un token usando otro request que también necesita token.
// ----------------------------------------------------------------------------
builder.Services.AddHttpClient("OAuthClient", client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
});

// Acceso a datos y servicio de orquestación con ciclo de vida por request HTTP.
builder.Services.AddScoped<OperationRepository>();
builder.Services.AddScoped<DataOrchestrationService>();

var app = builder.Build();

app.UseHttpsRedirection();
app.UseAuthorization();
app.MapControllers();

app.Run();
