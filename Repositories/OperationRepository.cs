using Microsoft.Data.SqlClient;
using Nyxn.Orchestrator.Models;

namespace Nyxn.Orchestrator.Repositories;

// ----------------------------------------------------------------------------
// OperationRepository — Acceso a datos para operaciones logísticas
//
// RESPONSABILIDAD:
//   Leer desde SQL Server las operaciones pendientes creadas por el Bloque 1.
//   Se usa ADO.NET para mantener el ejemplo liviano y explícito, sin agregar
//   una capa ORM cuando la prueba solo necesita consumir registros.
//
// FUENTE:
//   dbo.vw_OperacionesPendientes expone operaciones en estado PENDIENTE o
//   EN_PROCESO, según el script SQL de la base NyxnLogistica.
// ----------------------------------------------------------------------------
public class OperationRepository
{
    private readonly string _connectionString;

    public OperationRepository(IConfiguration config)
    {
        _connectionString = config.GetConnectionString("NyxnLogistics")
            ?? throw new InvalidOperationException("Connection string 'NyxnLogistics' is not configured.");
    }

    public async Task<IReadOnlyCollection<LogisticsOperation>> GetPendingOperationsAsync(
        int maxRows,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT TOP (@MaxRows)
                OperacionId,
                ClienteId,
                TipoOperacion,
                Monto,
                Moneda,
                Estado,
                FechaOperacion,
                Referencia
            FROM dbo.vw_OperacionesPendientes
            ORDER BY FechaOperacion ASC, OperacionId ASC;
            """;

        var operations = new List<LogisticsOperation>();

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("@MaxRows", maxRows);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            operations.Add(new LogisticsOperation
            {
                OperationId = reader.GetInt64(reader.GetOrdinal("OperacionId")),
                ClientId = reader.GetInt32(reader.GetOrdinal("ClienteId")),
                OperationType = reader.GetString(reader.GetOrdinal("TipoOperacion")),
                Amount = reader.GetDecimal(reader.GetOrdinal("Monto")),
                Currency = reader.GetString(reader.GetOrdinal("Moneda")),
                Status = reader.GetString(reader.GetOrdinal("Estado")),
                OperationDate = reader.GetDateTime(reader.GetOrdinal("FechaOperacion")),
                Reference = reader.IsDBNull(reader.GetOrdinal("Referencia"))
                    ? null
                    : reader.GetString(reader.GetOrdinal("Referencia"))
            });
        }

        return operations;
    }
}
