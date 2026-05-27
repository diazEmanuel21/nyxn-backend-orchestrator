using Microsoft.AspNetCore.Mvc;
using Nyxn.Orchestrator.Models;
using Nyxn.Orchestrator.Services;

namespace Nyxn.Orchestrator.Controllers;

[ApiController]
[Route("api/[controller]")]
public class OrchestrationController : ControllerBase
{
    private readonly DataOrchestrationService _orchestrationService;
    private readonly ILogger<OrchestrationController> _logger;

    public OrchestrationController(
        DataOrchestrationService orchestrationService,
        ILogger<OrchestrationController> logger)
    {
        _orchestrationService = orchestrationService;
        _logger = logger;
    }

    // GET api/orchestration/pending?maxRows=100
    // Permite validar la conexión a SQL Server sin llamar al servicio externo.
    [HttpGet("pending")]
    public async Task<IActionResult> GetPendingOperations(
        [FromQuery] int maxRows = 100,
        CancellationToken cancellationToken = default)
    {
        if (maxRows <= 0)
            return BadRequest("maxRows must be greater than zero.");

        try
        {
            var operations = await _orchestrationService.GetPendingOperationsAsync(maxRows, cancellationToken);
            return Ok(operations);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error while reading pending operations.");
            return StatusCode(500, "Internal error while reading pending operations.");
        }
    }

    // POST api/orchestration/process
    // Recibe un lote de operaciones y las despacha en paralelo al servicio externo.
    [HttpPost("process")]
    public async Task<IActionResult> ProcessBatch(
        [FromBody] IEnumerable<LogisticsOperation> operations,
        CancellationToken cancellationToken)
    {
        var operationList = operations.ToList();

        if (operationList.Count == 0)
            return BadRequest("Batch cannot be empty.");

        try
        {
            var results = await _orchestrationService.ProcessOperationsAsync(operationList, cancellationToken);
            return Ok(results);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Request was cancelled by the client.");
            return StatusCode(499, "Request was cancelled.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error in orchestration.");
            return StatusCode(500, "Internal error while processing operations.");
        }
    }

    // POST api/orchestration/process-pending?maxRows=50000
    // Lee las operaciones pendientes desde SQL Server y las despacha en paralelo.
    [HttpPost("process-pending")]
    public async Task<IActionResult> ProcessPendingOperations(
        [FromQuery] int maxRows = 50000,
        CancellationToken cancellationToken = default)
    {
        if (maxRows <= 0)
            return BadRequest("maxRows must be greater than zero.");

        try
        {
            var results = await _orchestrationService.ProcessPendingOperationsAsync(maxRows, cancellationToken);
            return Ok(results);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Request was cancelled by the client.");
            return StatusCode(499, "Request was cancelled.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error while processing pending operations.");
            return StatusCode(500, "Internal error while processing pending operations.");
        }
    }
}
