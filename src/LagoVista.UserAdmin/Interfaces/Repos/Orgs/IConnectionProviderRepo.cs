using LagoVista.UserAdmin.Models.Orgs;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace LagoVista.UserAdmin.Interfaces.Repos.Orgs
{
    public interface IConnectionProviderRepo
    {
        Task<List<ConnectionProvider>> ListAsync(string organizationId);
        Task CreateAsync(ConnectionProvider provider);
        Task UpdateAsync(ConnectionProvider provider);
    }
}
