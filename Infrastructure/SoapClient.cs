using System.Runtime.Serialization;
using System.ServiceModel;

namespace Nyxn.Orchestrator.Infrastructure;

// ----------------------------------------------------------------------------
// Contrato del servicio SOAP externo (legado)
//
// ESTRATEGIA PARA CONSUMIR SOAP EN .NET CORE:
//
//   .NET Core no incluye System.Web.Services, que era exclusivo de .NET Framework.
//   La forma práctica en .NET moderno es usar WCF Client Libraries
//   (System.ServiceModel.Http), disponibles para clientes SOAP.
//
//   OPCIÓN A — dotnet-svcutil:
//     Recomendado para WSDLs reales o complejos. Genera automáticamente el proxy:
//       dotnet tool install --global dotnet-svcutil
//       dotnet-svcutil https://servicio-externo.com/soap?wsdl
//
//   OPCIÓN B — Contrato manual con [ServiceContract]:
//     Útil cuando se quiere mostrar la idea en una prueba técnica o cuando el
//     contrato es pequeño y controlado.
//
//   PAYLOADS PESADOS:
//     BasicHttpBinding permite configurar límites y streaming. MaxReceivedMessageSize
//     evita cargas ilimitadas en memoria, y TransferMode.Streamed permite procesar
//     el XML como flujo cuando el servicio SOAP lo soporta.
// ----------------------------------------------------------------------------
[ServiceContract(Namespace = "http://servicios.externo.com/logistica")]
public interface ILogisticsSoapService
{
    // Sincroniza una operación logística hacia el sistema externo.
    [OperationContract]
    Task<SynchronizationResponse> SynchronizeOperationAsync(SynchronizationRequest request);

    // Consulta el estado de una operación previamente enviada.
    [OperationContract]
    Task<OperationStatus> GetOperationStatusAsync(long operationId);
}

// DTOs de los mensajes SOAP. En producción suelen generarse con dotnet-svcutil.
[DataContract]
public class SynchronizationRequest
{
    [DataMember] public long OperationId { get; set; }
    [DataMember] public string OperationType { get; set; } = string.Empty;
    [DataMember] public decimal Amount { get; set; }
    [DataMember] public string Currency { get; set; } = string.Empty;
    [DataMember] public DateTime OperationDate { get; set; }
}

[DataContract]
public class SynchronizationResponse
{
    [DataMember] public bool Succeeded { get; set; }
    [DataMember] public string? ErrorCode { get; set; }
    [DataMember] public string? Message { get; set; }
}

[DataContract]
public class OperationStatus
{
    [DataMember] public long OperationId { get; set; }
    [DataMember] public string Status { get; set; } = string.Empty;
    [DataMember] public DateTime LastUpdatedAt { get; set; }
}

// Cliente SOAP concreto basado en WCF ClientBase<T>.
public class LogisticsSoapClient : ClientBase<ILogisticsSoapService>, ILogisticsSoapService
{
    public LogisticsSoapClient(string endpointUrl) : base(
        new BasicHttpBinding
        {
            MaxReceivedMessageSize = 100 * 1024 * 1024,
            TransferMode = TransferMode.Streamed,
            SendTimeout = TimeSpan.FromSeconds(30),
            ReceiveTimeout = TimeSpan.FromSeconds(60),
        },
        new EndpointAddress(endpointUrl))
    { }

    public Task<SynchronizationResponse> SynchronizeOperationAsync(SynchronizationRequest request)
        => Channel.SynchronizeOperationAsync(request);

    public Task<OperationStatus> GetOperationStatusAsync(long operationId)
        => Channel.GetOperationStatusAsync(operationId);
}
