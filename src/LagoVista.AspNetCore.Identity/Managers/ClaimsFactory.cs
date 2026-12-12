// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: d4bfa7f10f1bc41e1bc85c2c67bcbf484af4dec168f008a4f485e389389ad30f
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.AspNetCore.Identity.Interfaces;
using LagoVista.Core;
using LagoVista.Core.Models;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.UserAdmin.Models.Users;
using RingCentral;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;

namespace LagoVista.AspNetCore.Identity.Managers
{
    public class ClaimsFactory : IClaimsFactory
    {
        private readonly IAdminLogger _logger;

        public ClaimsFactory(IAdminLogger logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger)); 
        }

        public const string None = "-";

        public const string Logintype = "com.lagovista.iot.logintype";
        public const string InstanceId = "com.lagovista.iot.instanceid";
        public const string AppInstanceId = "com.lagovista.iot.appinstanceid";

        // Call only on a principal authenticated by the host's JWT validation pipeline.
        // Missing, duplicate or restricted identity claims cannot establish installation authority.
        public static string GetAuthenticatedAppInstanceId(ClaimsPrincipal principal)
        {
            if (principal?.Identity?.IsAuthenticated != true ||
                principal.HasClaim(Anonymous, Boolean.TrueString) ||
                principal.HasClaim(IdentityStage, VisitorIdentityStage) ||
                principal.HasClaim(IdentityStage, ProvisionalIdentityStage))
                return null;

            var users = principal.FindAll(CurrentUserId).ToArray();
            var instances = principal.FindAll(AppInstanceId).ToArray();
            return users.Length == 1 && !String.IsNullOrWhiteSpace(users[0].Value) &&
                instances.Length == 1 && !String.IsNullOrWhiteSpace(instances[0].Value)
                ? instances[0].Value : null;
        }
        public const string InstanceName = "com.lagovista.iot.instancename";
        public const string HostId = "com.lagovista.iot.hostid";
        public const string HostName = "com.lagovista.iot.hostname";
        public const string Bio = "com.lagovista.iot.bio";
        public const string Organization = "com.lagovista.iot.organization";
        public const string Avatar = "com.lagovista.iot.avatar";
        public const string ExternalAccountVerified = "com.lagovista.iot.externalaccount.verified";
        public const string ExternalAccountName = "com.lagovista.iot.externalaccount.name";
        public const string CurrentUserId = "com.lagovista.iot.userid";
        public const string CurrentUserName = "com.lagovista.iot.username";
        public const string CurrentOrgNamespace = "com.lagovista.iot.currentorgnamespace";
        public const string CurrentOrgName = "com.lagovista.iot.currentorgname";
        public const string CurrentOrgId = "com.lagovista.iot.currentorgid";
        public const string OAuthToken = "com.lagovista.iot.oauth.token";
        public const string OAuthTokenVerifier = "com.lagovista.iot.oauth.tokenverifier";
        public const string Anonymous = "com.lagovista.iot.anonymous";
        public const string ActorId = "com.lagovista.iot.actorid";
        public const string IdentityStage = "com.lagovista.iot.identitystage";
        public const string VisitorIdentityStage = "visitor";
        public const string ProvisionalIdentityStage = "provisional";
        public const string RegisteredIdentityStage = "registered";
        public const string EmailVerified = "com.lagovista.iot.emailverified";
        public const string PhoneVerfiied = "com.lagovista.iot.phoneverified";
        public const string IsSystemAdmin = "com.lagovista.iot.issystemadmin";
        public const string IsPreviewUser = "com.lagovista.iot.ispreviewuser";
        public const string IsOrgAdmin = "com.lagovista.iot.isorgadmin";
        public const string IsAppBuilder = "com.lagovista.iot.isappbuilder";
        public const string IsUserDevice = "com.lagovista.iot.isuserdevice";
        public const string IsFinancceAdmin = "com.lagovista.iot.isfinanceadmin";
        public const string IsCustomerAdmin = "com.lagovista.iot.iscustomerdmin";
        public const string CurrentUserProfilePictureurl = "com.lagovista.iot.currentprofilepictureurl";

        public const string DeviceUniqueId = "com.lagovista.iot.deviceuniqueid";
        public const string DeviceId = "com.lagovista.iot.deviceid";
        public const string DeviceName = "com.lagovista.iot.devicename";
        public const string DeviceRepoId = "com.lagovista.iot.devicerepoid";
        public const string DeviceRepoName = "com.lagovista.iot.devicereponame";
        public const string DeviceConfigId = "com.lagovista.iot.deviceconfigid";
        public const string DeviceConfigName = "com.lagovista.iot.deviceconfigname";

        public const string CustomerId = "com.lagovista.iot.customerid";
        public const string CustomerName = "com.lagovista.iot.customername";
        public const string CustomerContactId = "com.lagovista.iot.customercontactid";
        public const string CustomerContactName = "com.lagovista.iot.customercontactname";

        public const string MfaStepUpTimeStamp = "com.lagovista.iot.mfa.stepuptimestamp";
        public const string VerifyEmailSentTimeStamp = "com.lagovista.iot.mfa.verifyemailsenttimestamp";

        // support for unattended Kiosk authentication
        public const string KioskId = "com.lagovista.iot.kioskid";

        public const string SetupStatus = "com.lagovista.iot.mfa.setupstatus";

        // MFA / Step-up claims (claim-only enforcement)
        public const string TwoFactorEnabled = "com.lagovista.iot.mfa.twofactorenabled";
        public const string LastMfaDateTimeUtc = "com.lagovista.iot.mfa.lastmfadatetimeutc";
        public const string OrgRequireMfa = "com.lagovista.iot.org.requiremfa";
        public const string OrgMfaFreshWindowMinutes = "com.lagovista.iot.org.mfafreshwindowminutes";

        // Administrative authorization consumes a single true claim from an authenticated
        // identity, never mere presence or an ambiguous combination of claims.
        public static bool HasPrivilegeClaim(ClaimsPrincipal principal, string claimType)
        {
            if (principal?.Identity is not ClaimsIdentity identity || !identity.IsAuthenticated)
                return false;

            bool RestrictedFlag(string type) => principal.FindAll(type).Any(c =>
                !String.Equals(c.Value, Boolean.FalseString, StringComparison.OrdinalIgnoreCase));

            if (RestrictedFlag(Anonymous) || RestrictedFlag(IsUserDevice) ||
                principal.FindAll(IdentityStage).Any(c => c.Value != RegisteredIdentityStage) ||
                principal.FindAll(Logintype).Any(c => c.Value == nameof(DeviceOwnerUser) ||
                    c.Value == LoginTypes.DeviceOwner.ToString()))
                return false;

            var claims = principal.FindAll(claimType).ToArray();
            return claims.Length == 1 && identity.Claims.Contains(claims[0]) &&
                String.Equals(claims[0].Value, Boolean.TrueString, StringComparison.OrdinalIgnoreCase);
        }

        private void LogClaims(AppUser user, List<Claim> claims)
        {
            var args = claims.Select(c => $"={c.Value}".ToKVP(c.Type));

            _logger.Trace($"{this.Tag()} - Adding/updating Claims for User {user.UserName} {user.Email}", args.ToArray());
        }

        public List<Claim> GetClaims(AppUser user)
        {
            if (user.LoginType == LoginTypes.DeviceOwner) return GetClaimsForDeviceOwner(user);

            var isOwner = user.CurrentOrganizationRoles?.Any(role => role?.Id == "ACDC1BADF00D1CAFEF12CE0FF55F2B01") == true;

            var claims = new List<Claim> {
                new Claim(Logintype, user.LoginType.ToString()),
                new Claim(ClaimTypes.NameIdentifier, user.Id),
                new Claim(SetupStatus, user.GetUserSetupState().ToString()),
                new Claim(ClaimTypes.GivenName, !string.IsNullOrWhiteSpace(user.FirstName) ? user.FirstName : None),
                new Claim(ClaimTypes.Surname, !string.IsNullOrWhiteSpace(user.LastName) ? user.LastName : None),
                new Claim(ClaimTypes.Email, !string.IsNullOrEmpty(user.Email) ? user.Email : None),
                new Claim(CurrentUserName, String.IsNullOrEmpty(user.UserName) ? user.Email : user.UserName),
                new Claim(Avatar, user.ProfileImage.ImageUrl),
                new Claim(CurrentUserId, user.Id),
                new Claim(IsPreviewUser, user.IsPreviewUser.ToString().ToLower()),
                new Claim(ExternalAccountVerified, user.ExternalLogins.Any().ToString()),
                new Claim(EmailVerified, user.EmailConfirmed.ToString()),
                new Claim(PhoneVerfiied, user.PhoneNumberConfirmed.ToString()),
                new Claim(IsSystemAdmin, user.IsSystemAdmin.ToString()),
                new Claim(IsOrgAdmin, (user.IsOrgAdmin || isOwner).ToString()),
                new Claim(IsAppBuilder, user.IsAppBuilder.ToString()),
                new Claim(IsUserDevice, user.IsUserDevice.ToString()),
                new Claim(IsCustomerAdmin, user.IsCustomerAdmin.ToString()),
                new Claim(IsFinancceAdmin, (user.IsFinanceAdmin || isOwner).ToString()),
                new Claim(CurrentOrgNamespace, user.CurrentOrganization == null ? None : user.CurrentOrganization.Namespace),
                new Claim(CurrentOrgName, user.CurrentOrganization == null ? None : user.CurrentOrganization.Text),
                new Claim(CurrentOrgId, user.CurrentOrganization == null ? None : user.CurrentOrganization.Id),
                new Claim(CurrentUserProfilePictureurl, user.ProfileImage.ImageUrl),

                // MFA/Step-up
                new Claim(TwoFactorEnabled, user.TwoFactorEnabled.ToString()),
                new Claim(LastMfaDateTimeUtc, String.IsNullOrEmpty(user.LastMfaDateTimeUtc) ? None : user.LastMfaDateTimeUtc),
                new Claim(OrgRequireMfa, (user.CurrentOrganization != null && user.CurrentOrganization.RequireMfa).ToString()),
                new Claim(OrgMfaFreshWindowMinutes, (user.CurrentOrganization != null ? user.CurrentOrganization.MfaFreshWindowMinutes : 15).ToString()),
            };

            if(!String.IsNullOrWhiteSpace(user.VerifyEmailSentTimeStamp))
                claims.Add(new Claim(VerifyEmailSentTimeStamp, user.VerifyEmailSentTimeStamp));

            if (user.CurrentOrganizationRoles != null)
            {
                foreach (var role in user.CurrentOrganizationRoles)
                {
                    claims.Add(new Claim(ClaimTypes.Role, role.Key));
                }
            }

            if (user.Customer != null)
            {
                claims.Add(new Claim(CustomerId, user.Customer.Id));
                claims.Add(new Claim(CustomerName, user.Customer.Text));
            }

            if (user.CustomerContact != null)
            {
                claims.Add(new Claim(CustomerContactId, user.CustomerContact.Id));
                claims.Add(new Claim(CustomerContactName, user.CustomerContact.Text));
            }

            if (user.DeviceRepo != null)
            {
                claims.Add(new Claim(DeviceRepoId, user.DeviceRepo.Id));
                claims.Add(new Claim(DeviceRepoName, user.DeviceRepo.Text));
            }
            else if (user.CurrentRepo != null)
            {
                claims.Add(new Claim(DeviceRepoId, user.CurrentRepo.Id));
                claims.Add(new Claim(DeviceRepoName, user.CurrentRepo.Text));
            }

            if (user.CurrentInstance != null)
            {
                claims.Add(new Claim(InstanceId, user.CurrentInstance.Id));
                claims.Add(new Claim(InstanceName, user.CurrentInstance.Text));
            }

            return claims;
        }

        public List<Claim> GetClaimsForAnonymousVisitor(AppUser user, string actorId)
        {
            return GetClaimsForRestrictedIdentity(user, actorId, VisitorIdentityStage);
        }

        public List<Claim> GetClaimsForProvisionalIdentity(AppUser user, string actorId)
        {
            return GetClaimsForRestrictedIdentity(user, actorId, ProvisionalIdentityStage);
        }

        private static List<Claim> GetClaimsForRestrictedIdentity(AppUser user, string actorId, string identityStage)
        {
            if (user == null) throw new ArgumentNullException(nameof(user));
            if (String.IsNullOrWhiteSpace(user.Id)) throw new ArgumentException("The shared anonymous AppUser must have an id.", nameof(user));
            if (String.IsNullOrWhiteSpace(actorId)) throw new ArgumentNullException(nameof(actorId));
            if (user.CurrentOrganization == null) throw new ArgumentException("The shared anonymous AppUser must have a current organization.", nameof(user));
            if (String.IsNullOrWhiteSpace(user.CurrentOrganization.Id)) throw new ArgumentException("The shared anonymous organization must have an id.", nameof(user));
            if (String.IsNullOrWhiteSpace(user.CurrentOrganization.Text)) throw new ArgumentException("The shared anonymous organization must have a name.", nameof(user));
            if (String.IsNullOrWhiteSpace(user.CurrentOrganization.Namespace)) throw new ArgumentException("The shared anonymous organization must have a namespace.", nameof(user));

            var currentUserName = String.IsNullOrWhiteSpace(user.UserName) ? user.Email : user.UserName;
            if (String.IsNullOrWhiteSpace(currentUserName)) throw new ArgumentException("The shared anonymous AppUser must have a user name or email.", nameof(user));

            return new List<Claim>
            {
                new Claim(Logintype, user.LoginType.ToString()),
                new Claim(ClaimTypes.NameIdentifier, user.Id),
                new Claim(CurrentUserName, currentUserName),
                new Claim(CurrentUserId, user.Id),
                new Claim(CurrentOrgNamespace, user.CurrentOrganization.Namespace),
                new Claim(CurrentOrgName, user.CurrentOrganization.Text),
                new Claim(CurrentOrgId, user.CurrentOrganization.Id),
                new Claim(Anonymous, Boolean.TrueString),
                new Claim(ActorId, actorId),
                new Claim(IdentityStage, identityStage),
                new Claim(IsPreviewUser, Boolean.FalseString),
                new Claim(ExternalAccountVerified, Boolean.FalseString),
                new Claim(EmailVerified, Boolean.FalseString),
                new Claim(PhoneVerfiied, Boolean.FalseString),
                new Claim(IsSystemAdmin, Boolean.FalseString),
                new Claim(IsOrgAdmin, Boolean.FalseString),
                new Claim(IsAppBuilder, Boolean.FalseString),
                new Claim(IsUserDevice, Boolean.FalseString),
                new Claim(IsCustomerAdmin, Boolean.FalseString),
                new Claim(IsFinancceAdmin, Boolean.FalseString),
                new Claim(TwoFactorEnabled, Boolean.FalseString),
                new Claim(OrgRequireMfa, Boolean.FalseString),
            };
        }

        public List<Claim> GetClaims(AppUser user, EntityHeader org, bool isOrgAdmin, bool isAppBuilder)
        {
            if (user.LoginType == LoginTypes.DeviceOwner) return GetClaimsForDeviceOwner(user);

            var isOwner = org != null && user.CurrentOrganization != null &&
                String.Equals(user.CurrentOrganization.Id.ToString(), org.Id, StringComparison.OrdinalIgnoreCase) &&
                user.CurrentOrganizationRoles?.Any(role => role?.Id == "ACDC1BADF00D1CAFEF12CE0FF55F2B01") == true;

            var claims = new List<Claim> {
                new Claim(Logintype, nameof(AppUser)),
                new Claim(ClaimTypes.NameIdentifier, user.Id),
                new Claim(SetupStatus, user.GetUserSetupState().ToString()),
                new Claim(ClaimTypes.GivenName, !string.IsNullOrWhiteSpace(user.FirstName) ? user.FirstName : None),
                new Claim(ClaimTypes.Surname, !string.IsNullOrWhiteSpace(user.LastName) ? user.LastName : None),
                new Claim(ClaimTypes.Email, !string.IsNullOrEmpty(user.Email) ? user.Email : None),
                new Claim(Avatar, user.ProfileImage.ImageUrl),
                new Claim(CurrentUserId, user.Id),
                new Claim(CurrentUserName, String.IsNullOrEmpty(user.UserName) ? user.Email : user.UserName),
                new Claim(ExternalAccountVerified, user.ExternalLogins.Any().ToString()),
                new Claim(IsPreviewUser, user.IsPreviewUser.ToString().ToLower()),
                new Claim(EmailVerified, user.EmailConfirmed.ToString()),
                new Claim(PhoneVerfiied, user.PhoneNumberConfirmed.ToString()),
                new Claim(IsSystemAdmin, user.IsSystemAdmin.ToString()),
                new Claim(IsOrgAdmin, (isOrgAdmin || isOwner).ToString()),
                new Claim(IsAppBuilder, isAppBuilder.ToString()),
                new Claim(IsUserDevice, user.IsUserDevice.ToString()),
                new Claim(IsFinancceAdmin, (user.IsFinanceAdmin || isOwner).ToString()),
                new Claim(IsCustomerAdmin, user.IsCustomerAdmin.ToString()),
                new Claim(CurrentOrgNamespace, user.CurrentOrganization?.Namespace ?? None),
                new Claim(CurrentOrgName, org == null ? None : org.Text),
                new Claim(CurrentOrgId, org == null ? None : org.Id),
                new Claim(CurrentUserProfilePictureurl, user.ProfileImage.ImageUrl),

                // MFA/Step-up
                new Claim(TwoFactorEnabled, user.TwoFactorEnabled.ToString()),
                new Claim(LastMfaDateTimeUtc, String.IsNullOrEmpty(user.LastMfaDateTimeUtc) ? None : user.LastMfaDateTimeUtc),
                new Claim(OrgRequireMfa, (user.CurrentOrganization != null && user.CurrentOrganization.RequireMfa).ToString()),
                new Claim(OrgMfaFreshWindowMinutes, (user.CurrentOrganization != null ? user.CurrentOrganization.MfaFreshWindowMinutes : 15).ToString()),
            };


            if (!String.IsNullOrWhiteSpace(user.VerifyEmailSentTimeStamp))
                claims.Add(new Claim(VerifyEmailSentTimeStamp, user.VerifyEmailSentTimeStamp));

            if (user.Customer != null)
            {
                claims.Add(new Claim(CustomerId, user.Customer.Id));
                claims.Add(new Claim(CustomerName, user.Customer.Text));
            }

            if (user.CustomerContact != null)
            {
                claims.Add(new Claim(CustomerContactId, user.CustomerContact.Id));
                claims.Add(new Claim(CustomerContactName, user.CustomerContact.Text));
            }

            if (user.DeviceRepo != null)
            {
                claims.Add(new Claim(DeviceRepoId, user.DeviceRepo.Id));
                claims.Add(new Claim(DeviceRepoName, user.DeviceRepo.Text));
            }

            if (user.CurrentInstance != null)
            {
                claims.Add(new Claim(InstanceId, user.CurrentInstance.Id));
                claims.Add(new Claim(InstanceName, user.CurrentInstance.Text));
            }

            if (user.CurrentOrganizationRoles != null)
            {
                foreach (var role in user.CurrentOrganizationRoles)
                {
                    claims.Add(new Claim(ClaimTypes.Role, role.Key));
                }
            }

            LogClaims(user, claims);

            return claims;
        }

        public List<Claim> GetClaimsForCustomer(AppUser owner)
        {
            if (string.IsNullOrEmpty(owner.Id)) throw new ArgumentNullException("Owner.Id");
            if (EntityHeader.IsNullOrEmpty(owner.OwnerOrganization)) throw new ArgumentNullException(nameof(AppUser.OwnerOrganization));
            if (EntityHeader.IsNullOrEmpty(owner.Customer)) throw new ArgumentNullException(nameof(AppUser.Customer));
            if (EntityHeader.IsNullOrEmpty(owner.CustomerContact)) throw new ArgumentNullException(nameof(AppUser.CustomerContact));
            if (EntityHeader.IsNullOrEmpty(owner.CurrentRepo)) throw new ArgumentNullException(nameof(AppUser.CurrentRepo));
            if (EntityHeader.IsNullOrEmpty(owner.CurrentInstance)) throw new ArgumentNullException(nameof(AppUser.CurrentInstance));

            var claims = new List<Claim>
            {
                new Claim(CurrentUserId, owner.Id),
                new Claim(SetupStatus, owner.GetUserSetupState().ToString()),
                new Claim(ClaimTypes.GivenName, !string.IsNullOrWhiteSpace(owner.FirstName) ? owner.FirstName : None),
                new Claim(ClaimTypes.Surname, !string.IsNullOrWhiteSpace(owner.LastName) ? owner.LastName : None),
                new Claim(ClaimTypes.Email, !string.IsNullOrEmpty(owner.Email) ? owner.Email : None),
                new Claim(CurrentUserName, String.IsNullOrEmpty(owner.UserName) ? owner.Email : owner.UserName),
                new Claim(Logintype, "Customer"),
                new Claim(Anonymous, owner.IsAnonymous.ToString()),
                new Claim(EmailVerified, true.ToString()),
                new Claim(PhoneVerfiied, true.ToString()),
                new Claim(CurrentOrgNamespace, owner.CurrentOrganization?.Namespace ?? None),
                new Claim(CurrentOrgName, owner.OwnerOrganization.Text),
                new Claim(CurrentOrgId, owner.OwnerOrganization.Id),
                new Claim(CurrentOrgName, owner.OwnerOrganization.Text),
                new Claim(CurrentOrgId, owner.OwnerOrganization.Id),
                new Claim(InstanceId, owner.CurrentInstance.Id),
                new Claim(InstanceName, owner.CurrentInstance.Text),
                new Claim(DeviceRepoId, owner.CurrentRepo.Id),
                new Claim(DeviceRepoName, owner.CurrentRepo.Text),
                new Claim(CustomerId, owner.Customer.Id),
                new Claim(CustomerName, owner.Customer.Text),
                new Claim(CustomerContactId, owner.CustomerContact.Id),
                new Claim(CustomerContactName, owner.CustomerContact.Text),
            };


            if (!String.IsNullOrWhiteSpace(owner.VerifyEmailSentTimeStamp))
                claims.Add(new Claim(VerifyEmailSentTimeStamp, owner.VerifyEmailSentTimeStamp));

            LogClaims(owner, claims);

            return claims;
        }

        private Claim AddClaim(string type, string value)
        {
            if(String.IsNullOrEmpty(value))
                throw new ArgumentNullException($"Claim value for {type} cannot be null or empty.");

            return new Claim(type, value);
        }

        public List<Claim> GetClaimsForDeviceOwner(AppUser owner)
        {
            if (string.IsNullOrEmpty(owner.Id)) throw new ArgumentNullException("Owner.Id");
            if (EntityHeader.IsNullOrEmpty(owner.OwnerOrganization)) throw new ArgumentNullException(nameof(DeviceOwnerUser.OwnerOrganization));
            if (EntityHeader.IsNullOrEmpty(owner.CurrentDevice)) throw new ArgumentNullException(nameof(DeviceOwnerUser.CurrentDevice));
            if (EntityHeader.IsNullOrEmpty(owner.CurrentRepo)) throw new ArgumentNullException(nameof(DeviceOwnerUser.CurrentRepo));
            if (EntityHeader.IsNullOrEmpty(owner.CurrentDeviceConfig)) throw new ArgumentNullException(nameof(DeviceOwnerUser.CurrentDeviceConfig));
            if (String.IsNullOrEmpty(owner.CurrentDeviceId)) throw new ArgumentNullException(nameof(DeviceOwnerUser.CurrentDeviceId));

            var claims = new List<Claim>
            {
                AddClaim(CurrentUserId, owner.Id),
                AddClaim(CurrentUserName, owner.UserName ?? owner.Email ?? owner.PhoneNumber ?? None),
                AddClaim(ClaimTypes.GivenName, !string.IsNullOrWhiteSpace(owner.FirstName) ? owner.FirstName : None),
                AddClaim(ClaimTypes.Surname, !string.IsNullOrWhiteSpace(owner.LastName) ? owner.LastName : None),
                AddClaim(ClaimTypes.Email, !string.IsNullOrEmpty(owner.Email) ? owner.Email : None),
                AddClaim(Logintype, nameof(DeviceOwnerUser)),
                AddClaim(Anonymous, owner.IsAnonymous.ToString()),
                AddClaim(EmailVerified, true.ToString()),
                AddClaim(PhoneVerfiied, true.ToString()),
                AddClaim(IsCustomerAdmin, owner.IsCustomerAdmin.ToString()),
                AddClaim(CurrentOrgNamespace, owner.CurrentOrganization?.Namespace ?? "anonymous"),
                AddClaim(CurrentOrgName, owner.OwnerOrganization.Text),
                AddClaim(CurrentOrgId, owner.OwnerOrganization.Id),
                AddClaim(DeviceId, owner.CurrentDeviceId),
                AddClaim(DeviceRepoId, owner.CurrentRepo.Id),
                AddClaim(DeviceRepoName, owner.CurrentRepo.Text),
                AddClaim(DeviceUniqueId, owner.CurrentDevice.Id),
                AddClaim(DeviceName, owner.CurrentDevice.Text),
                AddClaim(DeviceConfigId, owner.CurrentDeviceConfig.Id),
                AddClaim(DeviceConfigName, owner.CurrentDeviceConfig.Text),
            };

            if (!String.IsNullOrWhiteSpace(owner.VerifyEmailSentTimeStamp))
                claims.Add(new Claim(VerifyEmailSentTimeStamp, owner.VerifyEmailSentTimeStamp));

            LogClaims(owner, claims);

            return claims;
        }
    }
}
