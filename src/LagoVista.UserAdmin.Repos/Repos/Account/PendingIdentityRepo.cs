using LagoVista.CloudStorage.DocumentDB;
using LagoVista.CloudStorage.Interfaces;
using LagoVista.UserAdmin.Interfaces.Repos.Account;
using Security.Models;
using System.Linq;
using System.Threading.Tasks;

namespace LagoVista.UserAdmin.Repos.Repos.Account
{
    public class PendingIdentityRepo : DocumentDBRepoBase<PendingIdentity>, IPendingIdentityRepo
    {
        public PendingIdentityRepo(IDocumentCloudCachedServices services) :
            base(services)
        {
        }

        public Task AddPendingIdentityAsync(PendingIdentity identity)
        {
            return CreateDocumentAsync(identity);
        }

        public Task DeletePendingIdentityAsync(string pendingIdentityId)
        {
            return DeleteDocumentAsync(pendingIdentityId);
        }

        public Task<PendingIdentity> GetPendingIdentityAsync(string pendingIdentityId)
        {
            return GetDocumentAsync(pendingIdentityId);
        }

        public async Task<PendingIdentity> GetPendingIdentityByEmailAsync(string email)
        {
            var identity = await QueryAsync(rec => rec.RegisteredEmail == email);
            return identity.FirstOrDefault();
        }

        public async Task<PendingIdentity> GetResolvedRegistrationAsync(string email, string userId)
        {
            var identities = await QueryAsync(rec => rec.RegisteredEmail == email && rec.ResolutionTargetUserId == userId && rec.IsDeleted != true);
            return identities.SingleOrDefault();
        }

        public Task UpdatePendingIndentiyAsync(PendingIdentity identity)
        {
            return UpsertDocumentAsync(identity);
        }
    }
}
