using LagoVista.Core.Validation;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.UserAdmin.Interfaces
{
    // Connectors own the vendor protocol and receive credentials only inside the execution boundary.
    public interface IConnectionProviderConnector
    {
        string ConnectorType { get; }
        string DisplayName { get; }
        Task<InvokeResult> TestAsync(string secret, CancellationToken ct);
        Task<InvokeResult<TResponse>> ExecuteAsync<TResponse, TRequest>(string secret, TRequest request, CancellationToken ct);
    }
}
