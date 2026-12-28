using LagoVista.Core;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Models;
using LagoVista.Core.Validation;
using LagoVista.UserAdmin.Interfaces;
using LagoVista.UserAdmin.Interfaces.Repos.Orgs;
using LagoVista.UserAdmin.Models.Orgs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.UserAdmin.Managers
{
    // System-owned, reusable across integrations. Administration is restricted by the system-owner controller.
    public sealed class ConnectionProviderManager
    {
        private readonly IConnectionProviderRepo repo;
        private readonly ISecureStorage storage;
        private readonly IAppConfig config;
        private readonly ISystemUsers users;
        private readonly IEnumerable<IConnectionProviderConnector> connectors;

        public ConnectionProviderManager(IConnectionProviderRepo repo, ISecureStorage storage, IAppConfig config,
            ISystemUsers users, IEnumerable<IConnectionProviderConnector> connectors)
        {
            this.repo = repo;
            this.storage = storage;
            this.config = config;
            this.users = users;
            this.connectors = connectors;
        }

        private EntityHeader Owner => !String.IsNullOrWhiteSpace(config.SystemOwnerOrg?.Id)
            ? config.SystemOwnerOrg : throw new InvalidOperationException("Configure the system owner organization.");

        private static ConnectionProviderSummary Summary(ConnectionProvider record) => new ConnectionProviderSummary
        {
            Id = record.Id, Key = record.Key, Name = record.Name, ConnectorType = record.ConnectorType,
            IsConfigured = record.IsConfigured && !String.IsNullOrWhiteSpace(record.SecretId)
        };

        private Task<List<ConnectionProvider>> RecordsAsync() => repo.ListAsync(Owner.Id);

        private async Task<ConnectionProvider> FindAsync(string id) =>
            (await RecordsAsync()).SingleOrDefault(x => String.Equals(x.Id.ToString(), id, StringComparison.OrdinalIgnoreCase));

        public List<ConnectionProviderType> ListConnectorTypes() => connectors
            .Select(x => new ConnectionProviderType { Key = x.ConnectorType, Name = x.DisplayName })
            .OrderBy(x => x.Name).ToList();

        public async Task<List<ConnectionProviderSummary>> ListAsync() =>
            (await RecordsAsync()).OrderBy(x => x.Name).Select(Summary).ToList();

        public async Task<ConnectionProviderSummary> GetAsync(string id)
        {
            var record = await FindAsync(id);
            return record == null ? null : Summary(record);
        }

        public async Task<InvokeResult<ConnectionProviderSummary>> SaveAsync(ConnectionProviderInput input, EntityHeader user)
        {
            if (String.IsNullOrWhiteSpace(input?.Key) || String.IsNullOrWhiteSpace(input.Name) ||
                String.IsNullOrWhiteSpace(input.ConnectorType))
                return InvokeResult<ConnectionProviderSummary>.FromError("Enter a key, name and connector type.");
            var key = input.Key.Trim();
            LagoVistaKey stableKey;
            try { stableKey = new LagoVistaKey(key); }
            catch (FormatException) { return InvokeResult<ConnectionProviderSummary>.FromError("Use a valid platform stable key."); }
            if (!String.Equals(stableKey.Value, key, StringComparison.Ordinal))
                return InvokeResult<ConnectionProviderSummary>.FromError("Use a lowercase stable key.");
            var type = input.ConnectorType.Trim().ToLowerInvariant();
            var records = await RecordsAsync();
            var creating = String.IsNullOrWhiteSpace(input.Id);
            var record = creating ? null : records.SingleOrDefault(x => String.Equals(x.Id.ToString(), input.Id, StringComparison.OrdinalIgnoreCase));
            if (!creating && record == null)
                return InvokeResult<ConnectionProviderSummary>.FromError("Connection Provider not found.");
            if (records.Any(x => String.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase) && (record == null || x.Id != record.Id)))
                return InvokeResult<ConnectionProviderSummary>.FromError("This Connection Provider key already exists.");
            if (!creating && (!String.Equals(record.Key, key, StringComparison.Ordinal) || record.ConnectorType != type))
                return InvokeResult<ConnectionProviderSummary>.FromError("Key and connector type are stable. Create a new connection for a different connector.");
            if (creating && !connectors.Any(x => String.Equals(x.ConnectorType, type, StringComparison.OrdinalIgnoreCase)))
                return InvokeResult<ConnectionProviderSummary>.FromError("Unknown connector type. Select a registered connector: " + String.Join(", ", ListConnectorTypes().Select(x => x.Key)) + ".");
            if (creating)
                record = new ConnectionProvider { Key = stableKey, ConnectorType = type, OwnerOrganization = Owner,
                    CreatedBy = user, CreationDate = UtcTimestamp.Now, EntityType = nameof(ConnectionProvider) };
            record.Name = input.Name.Trim();
            record.LastUpdatedBy = user;
            record.LastUpdatedDate = UtcTimestamp.Now;
            if (creating) await repo.CreateAsync(record);
            else await repo.UpdateAsync(record);
            return InvokeResult<ConnectionProviderSummary>.Create(Summary(record));
        }

        public async Task<InvokeResult> RotateAsync(string id, string secret, EntityHeader user)
        {
            var record = await FindAsync(id);
            if (record == null) return InvokeResult.FromError("Connection Provider not found.");
            if (String.IsNullOrWhiteSpace(secret)) return InvokeResult.FromError("Enter the new credential.");
            try
            {
                var saved = await storage.AddSecretAsync(Owner, secret);
                if (!saved.Successful || String.IsNullOrWhiteSpace(saved.Result))
                    return InvokeResult.FromError("Secure storage could not save the credential.");
                var old = record.SecretId;
                record.SecretId = saved.Result;
                record.IsConfigured = true;
                record.LastUpdatedBy = user;
                record.LastUpdatedDate = UtcTimestamp.Now;
                await repo.UpdateAsync(record);
                if (!String.IsNullOrWhiteSpace(old) && old != record.SecretId)
                    await storage.RemoveSecretAsync(Owner, old);
                return InvokeResult.Success;
            }
            catch (Exception)
            {
                return InvokeResult.FromError("Credential update could not be confirmed. Reload the Connection Provider before retrying.");
            }
        }

        private async Task<InvokeResult<string>> CredentialAsync(ConnectionProvider record)
        {
            if (record == null || !record.IsConfigured || String.IsNullOrWhiteSpace(record.SecretId))
                return InvokeResult<string>.FromError("Configure the assigned Connection Provider in this environment.", "connection_provider_not_configured");
            try
            {
                var result = await storage.GetSecretAsync(Owner, record.SecretId, users.HostUser);
                if (result.Successful && !String.IsNullOrWhiteSpace(result.Result)) return result;
            }
            catch (Exception) { }
            return InvokeResult<string>.FromError("The Connection Provider credential is unavailable. Configure or rotate it in this environment.", "connection_provider_not_configured");
        }

        private IConnectionProviderConnector Connector(ConnectionProvider record) =>
            connectors.SingleOrDefault(x => String.Equals(x.ConnectorType, record.ConnectorType, StringComparison.OrdinalIgnoreCase));

        public async Task<InvokeResult> TestAsync(string id, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var record = await FindAsync(id);
            var credential = await CredentialAsync(record);
            if (!credential.Successful) return credential.ToInvokeResult();
            var connector = Connector(record);
            if (connector == null) return InvokeResult.FromError("No executable connector is registered for this connection type.");
            return await connector.TestAsync(credential.Result, ct);
        }

        public async Task<InvokeResult<TResponse>> ExecuteAsync<TResponse, TRequest>(EntityHeader assignment, TRequest request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var record = await FindAsync(assignment?.Id);
            var credential = await CredentialAsync(record);
            if (!credential.Successful) return credential.ToInvokeResult<TResponse>();
            var connector = Connector(record);
            if (connector == null)
                return InvokeResult<TResponse>.FromError("No executable connector is registered for the assigned Connection Provider.");
            return await connector.ExecuteAsync<TResponse, TRequest>(credential.Result, request, ct);
        }
    }
}
