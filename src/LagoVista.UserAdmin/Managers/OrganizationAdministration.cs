using LagoVista.Core.Models;
using LagoVista.UserAdmin.Interfaces.Repos.Orgs;
using LagoVista.UserAdmin.Models.Users;
using System;
using System.Threading.Tasks;

namespace LagoVista.UserAdmin.Managers
{
    internal static class OrganizationAdministration
    {
        internal static bool IsEnabledAdministratorIdentity(AppUser actor, EntityHeader org, EntityHeader user)
            => !EntityHeader.IsNullOrEmpty(org) && !EntityHeader.IsNullOrEmpty(user) &&
               actor != null && String.Equals(actor.Id, user.Id, StringComparison.OrdinalIgnoreCase) &&
               !actor.IsAccountDisabled && !actor.IsAnonymous && !actor.IsUserDevice &&
               actor.LoginType == LoginTypes.AppUser;

        internal static async Task<bool> IsAdministratorAsync(IOrgUserRepo memberships, AppUser actor, EntityHeader org, EntityHeader user)
        {
            if (!IsEnabledAdministratorIdentity(actor, org, user)) return false;
            var member = await memberships.GetOrgUserAsync(org.Id, user.Id);
            return member != null && member.IsOrgAdmin &&
                String.Equals(member.OrgId.ToString(), org.Id, StringComparison.OrdinalIgnoreCase) &&
                String.Equals(member.UserId.ToString(), user.Id, StringComparison.OrdinalIgnoreCase);
        }

        internal static async Task<bool> IsMemberAsync(IOrgUserRepo memberships, EntityHeader org, string userId)
        {
            if (EntityHeader.IsNullOrEmpty(org) || String.IsNullOrWhiteSpace(userId)) return false;
            var member = await memberships.GetOrgUserAsync(org.Id, userId);
            return member != null &&
                String.Equals(member.OrgId.ToString(), org.Id, StringComparison.OrdinalIgnoreCase) &&
                String.Equals(member.UserId.ToString(), userId, StringComparison.OrdinalIgnoreCase);
        }
    }
}
