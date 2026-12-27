using LagoVista.CloudStorage.DocumentDB;
using LagoVista.CloudStorage.Interfaces;
using LagoVista.UserAdmin.Interfaces.Repos.Orgs;
using LagoVista.UserAdmin.Models.Orgs;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace LagoVista.UserAdmin.Repos.Repos.Orgs
{
    public sealed class ConnectionProviderRepo : DocumentDBRepoBase<ConnectionProvider>, IConnectionProviderRepo
    {
        public ConnectionProviderRepo(IDocumentCloudCachedServices services) : base(services) { }

        public async Task<List<ConnectionProvider>> ListAsync(string organizationId) =>
            (await QueryAsync(x => x.OwnerOrganization.Id == organizationId && x.IsDeleted != true)).ToList();

        public Task CreateAsync(ConnectionProvider provider) => CreateDocumentAsync(provider);
        public Task UpdateAsync(ConnectionProvider provider) => UpsertDocumentAsync(provider);
    }
}
