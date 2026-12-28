using LagoVista.CloudStorage.Storage;
using LagoVista.Core.Interfaces;
using LagoVista.UserAdmin.Repos.Repos.Apps;
using System;
using System.Threading.Tasks;

namespace LagoVista.UserAdmin.Repos.ApplicationData.AppInstances
{
    public enum AppInstanceBaselinePresence
    {
        Neither,
        MongoOnly,
        LegacyOnly,
        Both
    }

    /// <summary>
    /// Internal-service diagnostic for a known authentication binding, supplied by a trusted
    /// caller. Never imports, updates, or returns authentication records. Presence is not
    /// proof of an installed software version or fleet-wide migration completeness.
    /// </summary>
    public sealed class AppInstanceBaselineReader
    {
        private readonly IApplicationDataStore _store;
        private readonly IAppConfig _config;
        private readonly ILegacyAppInstanceReader _legacy;

        public AppInstanceBaselineReader(IApplicationDataStore store, IAppConfig config,
            ILegacyAppInstanceReader legacy)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _legacy = legacy ?? throw new ArgumentNullException(nameof(legacy));
        }

        public async Task<AppInstanceBaselinePresence> InspectAsync(string userId, string instanceId)
        {
            var id = AppInstanceRecord.CreateId(userId, instanceId);
            var org = _config.SystemOwnerOrg;
            if (org == null || String.IsNullOrWhiteSpace(org.Id))
                throw new InvalidOperationException("SystemOwnerOrg is required for AppInstance storage.");

            var stored = await _store.GetAsync<AppInstanceRecord>(
                new StorageKey(id.Value, org.Id)).ConfigureAwait(false);
            var legacy = await _legacy.GetLegacyAsync(userId, instanceId).ConfigureAwait(false);

            if (stored != null && (stored.UserPartition != userId || stored.InstanceKey != instanceId ||
                stored.Organization?.Id != org.Id))
                throw new InvalidOperationException("Mongo AppInstance identity mismatch.");
            if (legacy != null && (legacy.PartitionKey != userId || legacy.RowKey != instanceId))
                throw new InvalidOperationException("Legacy AppInstance identity mismatch.");

            if (stored != null)
                return legacy == null ? AppInstanceBaselinePresence.MongoOnly : AppInstanceBaselinePresence.Both;
            return legacy == null ? AppInstanceBaselinePresence.Neither : AppInstanceBaselinePresence.LegacyOnly;
        }
    }
}
