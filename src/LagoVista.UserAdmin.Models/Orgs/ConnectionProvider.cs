using LagoVista.Core;
using LagoVista.Core.Models;

namespace LagoVista.UserAdmin.Models.Orgs
{
    // Platform definition. Credential values are never members of the persisted entity.
    [CollectionName("ConnectionProvider")]
    public sealed class ConnectionProvider : UserAdminModelBase
    {
        public string ConnectorType { get; set; }
        public string SecretId { get; set; }
        public bool IsConfigured { get; set; }
    }

    public sealed class ConnectionProviderType
    {
        public string Key { get; set; }
        public string Name { get; set; }
    }

    public sealed class ConnectionProviderSummary
    {
        public string Id { get; set; }
        public string Key { get; set; }
        public string Name { get; set; }
        public string ConnectorType { get; set; }
        public bool IsConfigured { get; set; }
    }

    public sealed class ConnectionProviderInput
    {
        public string Id { get; set; }
        public string Key { get; set; }
        public string Name { get; set; }
        public string ConnectorType { get; set; }
    }

    public sealed class ConnectionProviderCredentialInput
    {
        public string Secret { get; set; }
    }
}
