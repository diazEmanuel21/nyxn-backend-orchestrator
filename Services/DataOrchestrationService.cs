using System.Collections.Concurrent;
using System.Net.Http.Json;
using Nyxn.Orchestrator.Infrastructure;
using Nyxn.Orchestrator.Models;
using Nyxn.Orchestrator.Repositories;

namespace Nyxn.Orchestrator.Services;

// ----------------------------------------------------------------------------
// DataOrchestrationService — Servicio principal del Bloque 2
//
// RESPONSABILIDAD:
//   Orquestar la sincronización de operaciones logísticas desde la base de datos
//   hacia servicios externos REST y SOAP, procesando múltiples lotes en paralelo
//   sin bloquear el hilo principal del servidor.
//
// DECISIONES DE ARQUITECTURA:
//
//   1. async/await end-to-end:
//      Ninguna operación de I/O bloquea un hilo del ThreadPool. El hilo se libera
//      mientras espera respuestas de red o base de datos.
//
//   2. Parallel.ForEachAsync:
//      Controla el grado máximo de paralelismo. Sin límite, miles de operaciones
//      podrían crear demasiadas tareas simultáneas y degradar el servidor.
//
//   3. Errores aislados por lote:
//      Un lote fallido no cancela los demás. Cada fallo se captura y se convierte
//      en resultados fallidos para ese lote.
// ----------------------------------------------------------------------------
public class DataOrchestrationService
{
    private const int MaxDegreeOfParallelism = 10;
    private const int BatchSize = 100;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<DataOrchestrationService> _logger;
    private readonly IConfiguration _config;
    private readonly OperationRepository _operationRepository;

    public DataOrchestrationService(
        IHttpClientFactory httpClientFactory,
        ILogger<DataOrchestrationService> logger,
        IConfiguration config,
        OperationRepository operationRepository)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _config = config;
        _operationRepository = operationRepository;
    }

    // Lee operaciones pendientes desde SQL Server y luego reutiliza el flujo paralelo.
    public async Task<IReadOnlyCollection<LogisticsOperation>> GetPendingOperationsAsync(
        int maxRows = 50000,
        CancellationToken cancellationToken = default)
    {
        return await _operationRepository.GetPendingOperationsAsync(maxRows, cancellationToken);
    }

    // Lee operaciones pendientes desde SQL Server y luego reutiliza el flujo paralelo.
    public async Task<IReadOnlyCollection<DispatchResult>> ProcessPendingOperationsAsync(
        int maxRows = 50000,
        CancellationToken cancellationToken = default)
    {
        var operations = await _operationRepository.GetPendingOperationsAsync(maxRows, cancellationToken);

        if (operations.Count == 0)
        {
            _logger.LogInformation("No pending operations were found in SQL Server.");
            return Array.Empty<DispatchResult>();
        }

        return await ProcessOperationsAsync(operations, cancellationToken);
    }

    // Método principal: procesa todos los lotes en paralelo.
    public async Task<IReadOnlyCollection<DispatchResult>> ProcessOperationsAsync(
        IEnumerable<LogisticsOperation> operations,
        CancellationToken cancellationToken = default)
    {
        var operationList = operations.ToList();

        var batches = operationList
            .Select((operation, index) => new { operation, index })
            .GroupBy(item => item.index / BatchSize)
            .Select(group => group.Select(item => item.operation).ToList())
            .ToList();

        _logger.LogInformation(
            "Starting processing of {total} operations in {batches} batches (parallelism={parallelism})",
            operationList.Count,
            batches.Count,
            MaxDegreeOfParallelism);

        var results = new ConcurrentBag<DispatchResult>();

        await Parallel.ForEachAsync(
            batches,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = MaxDegreeOfParallelism,
                CancellationToken = cancellationToken
            },
            async (batch, batchCancellationToken) =>
            {
                try
                {
                    var batchResults = await DispatchBatchAsync(batch, batchCancellationToken);

                    foreach (var result in batchResults)
                        results.Add(result);
                }
                catch (OperationCanceledException)
                {
                    _logger.LogWarning("Processing was cancelled by CancellationToken.");
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(
                        ex,
                        "Error processing batch of {count} operations. Remaining batches will continue.",
                        batch.Count);

                    foreach (var operation in batch)
                    {
                        results.Add(new DispatchResult
                        {
                            OperationId = operation.OperationId,
                            Succeeded = false,
                            Error = ex.Message
                        });
                    }
                }
            });

        var succeeded = results.Count(result => result.Succeeded);
        var failed = results.Count(result => !result.Succeeded);

        _logger.LogInformation(
            "Processing completed. Succeeded: {succeeded} | Failed: {failed}",
            succeeded,
            failed);

        return results.ToList();
    }

    // Despacha un lote al servicio REST externo.
    private async Task<IEnumerable<DispatchResult>> DispatchBatchAsync(
        List<LogisticsOperation> batch,
        CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient("ExternalApiClient");
        var endpoint = _config["ExternalApi:OperationsEndpoint"];

        if (string.IsNullOrWhiteSpace(endpoint))
            throw new InvalidOperationException("External API operations endpoint is not configured.");

        _logger.LogDebug("Dispatching batch of {count} operations to {url}", batch.Count, endpoint);

        using var response = await client.PostAsJsonAsync(endpoint, batch, cancellationToken);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<IEnumerable<DispatchResult>>(cancellationToken)
            ?? throw new InvalidOperationException("External service returned an empty response.");
    }

    // Ejemplo de Task.WhenAll para consultas SOAP paralelas e independientes.
    public async Task<(OperationStatus FirstStatus, OperationStatus SecondStatus)> GetStatusesInParallelAsync(
        long firstOperationId,
        long secondOperationId,
        CancellationToken cancellationToken = default)
    {
        var soapEndpoint = _config["Soap:EndpointUrl"];

        if (string.IsNullOrWhiteSpace(soapEndpoint))
            throw new InvalidOperationException("SOAP endpoint URL is not configured.");

        var soapClient = new LogisticsSoapClient(soapEndpoint);

        var firstStatusTask = soapClient.GetOperationStatusAsync(firstOperationId);
        var secondStatusTask = soapClient.GetOperationStatusAsync(secondOperationId);

        await Task.WhenAll(firstStatusTask, secondStatusTask).WaitAsync(cancellationToken);

        return (await firstStatusTask, await secondStatusTask);
    }
}
