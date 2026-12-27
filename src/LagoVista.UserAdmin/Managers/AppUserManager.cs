// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: a77e7681868b2415b581263b07e235cbc6c1145fce94c5f503f1225a69364b76
// IndexVersion: 2
// --- END CODE INDEX META ---
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using LagoVista.Core.Models;
using LagoVista.Core.Validation;
using LagoVista.UserAdmin.Interfaces.Repos.Users;
using LagoVista.UserAdmin.Models.Users;
using LagoVista.Core.Interfaces;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.UserAdmin.Interfaces.Repos.Security;
using LagoVista.UserAdmin.Resources;
using LagoVista.UserAdmin.Interfaces.Managers;
using LagoVista.Core;
using LagoVista.Core.Models.UIMetaData;
using LagoVista.Core.Exceptions;
using LagoVista.UserAdmin.Interfaces.Repos.Orgs;
using System.Linq;
using System.Text;
using System.IO;
using Svg;
using System.Drawing.Imaging;
using RingCentral;
using LagoVista.UserAdmin.Interfaces;

namespace LagoVista.UserAdmin.Managers
{
    public class AppUserManager : AppUserManagerReadOnly, IAppUserManager
    {
        private readonly IAppUserRepo _appUserRepo;
        private readonly IOrganizationManager _orgManager;
        private readonly IAdminLogger _adminLogger;
        private readonly IAuthTokenManager _authTokenManager;
        private readonly IUserManager _userManager;
        private readonly ISignInManager _signInManager;
        private readonly IUserVerficationManager _userVerificationmanager;
        private readonly IAppConfig _appConfig;
        private readonly IOrgUserRepo _orgUserRepo;
        private readonly IOrganizationRepo _orgRepo;
        private readonly ISubscriptionManager _subscriptionManager;
        private readonly ISecureStorage _secureStorage;
        private readonly IAuthenticationLogManager _authLogMgr;
        private readonly IBackgroundServiceTaskQueue _backgroundTaskService;
        private readonly IUserRedirectServices _userRedirectServices;

        public AppUserManager(IAppUserRepo appUserRepo, IUserRoleRepo userRoleRepo, IDependencyManager depManager, ISecurity security, IAdminLogger logger, IOrganizationManager orgManager, IOrgUserRepo orgUserRepo, IAppConfig appConfig, IUserVerficationManager userVerificationmanager,
           IOrganizationRepo orgRepo, IAuthTokenManager authTokenManager, ISubscriptionManager subscriptionManager, IUserManager userManager, ISecureStorage secureStorage, IBackgroundServiceTaskQueue backgroundTaskService, IUserRedirectServices userRedirectServices,
           IAuthenticationLogManager authLogMgr, ISignInManager signInManager, IAdminLogger adminLogger) : base(appUserRepo, userRoleRepo, depManager, security, logger, appConfig)
        {
            _authLogMgr = authLogMgr ?? throw new ArgumentNullException(nameof(authLogMgr));
            _orgRepo = orgRepo ?? throw new ArgumentNullException(nameof(orgRepo));
            _orgManager = orgManager ?? throw new ArgumentNullException(nameof(orgManager));
            _appUserRepo = appUserRepo ?? throw new ArgumentNullException(nameof(appUserRepo));
            _orgUserRepo = orgUserRepo ?? throw new ArgumentNullException(nameof(orgUserRepo));
            _adminLogger = logger ?? throw new ArgumentNullException(nameof(logger));
            _authTokenManager = authTokenManager ?? throw new ArgumentNullException(nameof(authTokenManager));
            _signInManager = signInManager ?? throw new ArgumentNullException(nameof(signInManager));
            _userManager = userManager ?? throw new ArgumentNullException(nameof(userManager));
            _appConfig = appConfig ?? throw new ArgumentNullException(nameof(appConfig));
            _userVerificationmanager = userVerificationmanager ?? throw new ArgumentNullException(nameof(userVerificationmanager));
            _subscriptionManager = subscriptionManager ?? throw new ArgumentNullException(nameof(subscriptionManager));
            _secureStorage = secureStorage ?? throw new ArgumentNullException(nameof(secureStorage));
            _userRedirectServices = userRedirectServices ?? throw new ArgumentNullException(nameof(userRedirectServices));
            _backgroundTaskService = backgroundTaskService ?? throw new ArgumentNullException(nameof(backgroundTaskService));
        }

        public async Task<InvokeResult> AddUserAsync(AppUser user, EntityHeader org, EntityHeader updatedByUser)
        {
            ValidationCheck(user, Actions.Create);
            await AuthorizeAsync(user, AuthorizeResult.AuthorizeActions.Create, updatedByUser, org);

            if (!String.IsNullOrEmpty(user.Ssn))
            {
                var result = await _secureStorage.AddUserSecretAsync(user.ToEntityHeader(), user.Ssn);
                if (!result.Successful)
                    return result.ToInvokeResult();

                user.SsnSecretId = result.Result;
                user.Ssn = null;
                user.PrimaryOrganization = org;
            }

            await _appUserRepo.CreateAsync(user);

            return InvokeResult.Success;
        }

        public async Task<DependentObjectCheckResult> CheckInUse(string id, EntityHeader org, EntityHeader user)
        {
            var appUser = await _appUserRepo.FindByIdAsync(id);

            await AuthorizeAsync(appUser, AuthorizeResult.AuthorizeActions.Read, user, org);

            return await CheckForDepenenciesAsync(appUser);
        }

        public async Task<InvokeResult> DeleteUserAsync(String id, EntityHeader org, EntityHeader deletedByUser, bool softDelete = true)
        {
            _adminLogger.Trace($"{this.Tag()} - {deletedByUser.Text} deleting user id: {id}");

            if (String.IsNullOrEmpty(id)) throw new ArgumentNullException(nameof(id));

            if (id != deletedByUser.Id)
            {
                var deletedUser = await _appUserRepo.FindByIdAsync(deletedByUser.Id);
                if (!deletedUser.IsOrgAdmin && !deletedUser.IsSystemAdmin)
                {
                    await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.UserDeletionStarted, deletedByUser, org, extras: $"User Id: {id}");
                    await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.UserDeletionFailed, deletedByUser, org,  extras: $"User deleting user must be the same user being deleted, or deleting user must be an org admin, userid: {id}.");
                    return InvokeResult.FromError($"Can not delete user, user deleting user must be the same user being deleted, or deleting user must be an org admin.");
                }
            }

            var appUser = await _appUserRepo.FindByIdAsync(id);
            if (appUser == null)
            {
                await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.UserDeletionStarted, deletedByUser, org, extras: $"User Id: {id}");
                await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.UserDeletionFailed, deletedByUser, org, errors:"User Not FOund", extras: $"Could not find User Id: {appUser.Id}");

                throw new RecordNotFoundException(nameof(AppUser), id);
            }

            await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.UserDeletionStarted, deletedByUser, org, extras:$"Deleting user: {appUser.Name}, User Id: {appUser.Id}");

            var cantDeleteReason = new StringBuilder();

            
            var orgsToDelete = new List<EntityHeader>();
            if (appUser.Organizations != null)
            {
                foreach (var userOrg in appUser.Organizations)
                {
                    var users = await _orgUserRepo.GetUsersForOrgAsync(userOrg.Id);
                    var billingContactOrgs = await _orgRepo.GetBillingContactOrgsForUserAsync(userOrg.Id, id);

                    if (users.Count() == 1 && users.First().UserId == id)
                    {
                        if (await _orgRepo.HasBillingRecords(userOrg.Id))
                            cantDeleteReason.AppendLine($"Can not delete user, user is only contact for the organization {userOrg.Text} and can't remove the oranization.");
                        else
                            orgsToDelete.Add(userOrg);
                    }
                    else
                    {
                        if (billingContactOrgs.Any(org => org.Id == userOrg.Id))
                            cantDeleteReason.AppendLine($"Can not delete user, user is billing contact for the organization [{userOrg.Text}].");
                    }
                }
            }

            if(cantDeleteReason.Length > 0)
            {
                await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.UserDeletionSucceeded, deletedByUser, org, errors:cantDeleteReason.ToString(), extras: $"Could not delete user: {appUser.Name}, User Id: {appUser.Id}");
                return InvokeResult.FromError(cantDeleteReason.ToString());
            }

            foreach(var orgToDelete in orgsToDelete)
            {                
                await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.RemovingAllSubscriptionsForOrg, appUser.ToEntityHeader(), orgToDelete);
                await _subscriptionManager.DeleteSubscriptionsForOrgAsync(orgToDelete.Id, org, deletedByUser);
                await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.RemovedAllSubscriptionsForOrg, appUser.ToEntityHeader(), orgToDelete);

                await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.OrganizationDeletionStarted, appUser, extras: $"Org: {orgToDelete.Text}");
                await _orgRepo.DeleteOrgAsync(orgToDelete.Id);
                await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.OrganizationDeletionSucceeded, appUser, extras: $"Org: {orgToDelete.Text}");
            }

            _adminLogger.AddCustomEvent(Core.PlatformSupport.LogLevel.Message, this.Tag(), $"[{deletedByUser.Text}] deleted the user [{appUser.Name}]");

            await _appUserRepo.DeleteAsync(appUser, softDelete);

            await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.UserDeletionSucceeded, deletedByUser, org, extras: $"Deleted user: {appUser.Name}, User Id: {appUser.Id}");

            return InvokeResult.Success;
        }

        public async Task<InvokeResult> SetProfileImageAsync(string userId, ImageDetails profileImage, EntityHeader org, EntityHeader updatedByUser)
        {
            var existingUser = await _appUserRepo.FindByIdAsync(userId);
            if (profileImage == null)
            {
                return InvokeResult.FromError("Null profile image provided.");
            }

            if(profileImage.ImageUrl == null)
            {
                return InvokeResult.FromError("no image url provided with image details.");
            }

            existingUser.ProfileImage = profileImage;
            await AuthorizeAsync(existingUser, AuthorizeResult.AuthorizeActions.Update, updatedByUser, org);
            await _appUserRepo.UpdateAsync(existingUser);

            ClearUserSummaryFororgAsync(existingUser.CurrentOrganization.Id, org, updatedByUser);

            return InvokeResult.Success;
        }

        private void ClearUserSummaryFororgAsync(string orgId, EntityHeader org, EntityHeader user)
        {
            _backgroundTaskService.TryQueueBackgroundWorkItem(async (token) =>
            {
               await _orgManager.GetActiveUsersForOrganizationsAsync(orgId, false, org, user);
            });

        }

        public async Task<InvokeResult> UpdateUserAsync(CoreUserInfo user, EntityHeader org, EntityHeader updatedByUser)
        {
            ValidationCheck(user, Actions.Update);

            var existingUser = await _appUserRepo.FindByIdAsync(user.Id);
            existingUser.FirstName = user.FirstName;
            existingUser.LastName = user.LastName;
            existingUser.EmailSignature = user.EmailSignature;
            existingUser.Bio = user.Bio;
            existingUser.Title = user.Title;
            existingUser.Email = user.Email;
            existingUser.PhoneNumber = user.PhoneNumber;
            existingUser.TeamsAccountName = user.TeamsAccountName;
            existingUser.Address1 = user.Address1;
            existingUser.Address2 = user.Address2;
            existingUser.City = user.City;
            existingUser.State = user.State;
            existingUser.PostalCode = user.PostalCode;
            existingUser.Country = user.Country;
            existingUser.TimeZone = user.TimeZone;

            if (!String.IsNullOrEmpty(user.Ssn))
            {

                if (user.Id != updatedByUser.Id)
                    await AuthorizeFinanceAdminAsync(updatedByUser, org, $"{nameof(UpdateUserAsync)}_Update_SSN_For_Other_User", user.Id);

                if (existingUser.SsnSecretId != null)
                    await _secureStorage.RemoveUserSecretAsync(existingUser.ToEntityHeader(), existingUser.SsnSecretId);

                var result = await _secureStorage.AddUserSecretAsync(existingUser.ToEntityHeader(), user.Ssn);
                if (!result.Successful)
                    return result.ToInvokeResult();

                existingUser.SsnSecretId = result.Result;
                existingUser.Ssn = null;
                existingUser.PrimaryOrganization = org;
            }

            await AuthorizeAsync(existingUser, AuthorizeResult.AuthorizeActions.Update, updatedByUser, org);

            await _appUserRepo.UpdateAsync(existingUser);

            ClearUserSummaryFororgAsync(existingUser.CurrentOrganization.Id, org, updatedByUser);

            return InvokeResult.Success;
        }

        public async Task<InvokeResult> UpdateUserAsync(AppUser user, EntityHeader org, EntityHeader updatedByUser)
        {
            ValidationCheck(user, Actions.Update);

            await AuthorizeAsync(user, AuthorizeResult.AuthorizeActions.Update, updatedByUser, org);

            if (!String.IsNullOrEmpty(user.Ssn))
            {

                if (user.Id != updatedByUser.Id)
                    await AuthorizeFinanceAdminAsync(updatedByUser, org, $"{nameof(UpdateUserAsync)}_Update_SSN_For_Other_User", user.Id);

                if (user.SsnSecretId != null)
                    await _secureStorage.RemoveUserSecretAsync(user.ToEntityHeader(), user.SsnSecretId);

                var result = await _secureStorage.AddUserSecretAsync(user.ToEntityHeader(), user.Ssn);
                if (!result.Successful)
                    return result.ToInvokeResult();

                user.SsnSecretId = result.Result;
                user.Ssn = null;
            }

            await _appUserRepo.UpdateAsync(user);

            ClearUserSummaryFororgAsync(user.CurrentOrganization.Id, org, updatedByUser);

            return InvokeResult.Success;
        }

        public async Task<InvokeResult> AddUserSvgSignatureAsync(string svgSignature, EntityHeader user)
        {
            if (String.IsNullOrEmpty(svgSignature))
                return InvokeResult.FromError("No signature provided.");
            var appUser = await _appUserRepo.FindByIdAsync(user.Id);
            if (appUser == null)
                return InvokeResult.FromError($"Could not find user with id: {user.Id}.");

            var result = await _secureStorage.AddUserSecretAsync(user, svgSignature);
            if (!result.Successful)
                return result.ToInvokeResult();

            appUser.LastUpdatedBy = user;
            appUser.LastUpdatedDate = UtcTimestamp.Now;

            AddAuditHistory(appUser, nameof(appUser.SignatureSvgSecretId), appUser.SignatureSvgSecretId, result.Result);


            appUser.SignatureSvgSecretId = result.Result;
            await _appUserRepo.UpdateAsync(appUser);
            return InvokeResult.Success;
        }

        public async Task<InvokeResult> AddUserSvgInitialsAsync(string svgInitials, EntityHeader user)
        {
            if (String.IsNullOrEmpty(svgInitials))
                return InvokeResult.FromError("No signature provided.");
            var appUser = await _appUserRepo.FindByIdAsync(user.Id);
            if (appUser == null)
                return InvokeResult.FromError($"Could not find user with id: {user.Id}.");

            var result = await _secureStorage.AddUserSecretAsync(user, svgInitials);
            if (!result.Successful)
                return result.ToInvokeResult();

            appUser.LastUpdatedBy = user;
            appUser.LastUpdatedDate = UtcTimestamp.Now;

            AddAuditHistory(appUser, nameof(appUser.InitialsImageSvgSecretId),  appUser.InitialsImageSvgSecretId, result.Result);

            appUser.InitialsImageSvgSecretId = result.Result;
            await _appUserRepo.UpdateAsync(appUser);
            return InvokeResult.Success;
        }

        public async Task<InvokeResult<string>> GetUserSvgSignatureAsync(EntityHeader user)
        {
            var appUser = await _appUserRepo.FindByIdAsync(user.Id);
            if (appUser == null)
                return InvokeResult<string>.FromError($"Could not find user with id: {user.Id}.");

            if(String.IsNullOrEmpty(appUser.SignatureSvgSecretId))
                return InvokeResult<string>.FromError($"User with id: {user.Id} does not have a signature image.");

            var result = await _secureStorage.GetUserSecretAsync(user, appUser.SignatureSvgSecretId);
            return result;
        }

        public async Task<InvokeResult<string>> GetUserSvgInitialsAsync(EntityHeader user)
        {
            var appUser = await _appUserRepo.FindByIdAsync(user.Id);
            if (appUser == null)
                return InvokeResult<string>.FromError($"Could not find user with id: {user.Id}.");

            if (String.IsNullOrEmpty(appUser.InitialsImageSvgSecretId))
                return InvokeResult<string>.FromError($"User with id: {user.Id} does not have stored initials.");

            var result = await _secureStorage.GetUserSecretAsync(user, appUser.InitialsImageSvgSecretId);
            return result;
        }

        public async Task<InvokeResult<string>> GetUserSvgSignatureAsB64PngAsync(EntityHeader user)
        {
            var appUser = await _appUserRepo.FindByIdAsync(user.Id);
            if (appUser == null)
                return InvokeResult<string>.FromError($"Could not find user with id: {user.Id}.");

            if (String.IsNullOrEmpty(appUser.SignatureSvgSecretId))
                return InvokeResult<string>.FromError($"User with id: {user.Id} does not have a signature image.");

            var result = await _secureStorage.GetUserSecretAsync(user, appUser.SignatureSvgSecretId);
            if (!result.Successful)
                return result;

            var doc = SvgDocument.Open(result.Result);
            var image = doc.Draw();
            using (var imageStream = new MemoryStream())
            {
                image.Save(imageStream, ImageFormat.Png);
                imageStream.Seek(0, SeekOrigin.Begin);
                var buffer = imageStream.GetBuffer();
                var b64 = Convert.ToBase64String(buffer);
                return InvokeResult<string>.Create(b64);
            }
        }

        public async Task<InvokeResult<string>> GetUserSvgInitialsAsB64PngAsync(EntityHeader user)
        {
            var appUser = await _appUserRepo.FindByIdAsync(user.Id);
            if (appUser == null)
                return InvokeResult<string>.FromError($"Could not find user with id: {user.Id}.");

            if (String.IsNullOrEmpty(appUser.InitialsImageSvgSecretId))
                return InvokeResult<string>.FromError($"User with id: {user.Id} does not have stored initials.");

            var result = await _secureStorage.GetUserSecretAsync(user, appUser.InitialsImageSvgSecretId);
            if (!result.Successful)
                return result;

            var doc = SvgDocument.Open(result.Result);
            var image = doc.Draw();
            using (var imageStream = new MemoryStream())
            {
                image.Save(imageStream, ImageFormat.Png);
                imageStream.Seek(0, SeekOrigin.Begin);
                var buffer = imageStream.GetBuffer();
                var b64 = Convert.ToBase64String(buffer);
                return InvokeResult<string>.Create(b64);
            }
        }


        public async Task<InvokeResult> ClearUserSvgSignatureAsync(EntityHeader user)
        {
            var appUser = await _appUserRepo.FindByIdAsync(user.Id);
            if (appUser == null)
                return InvokeResult.FromError($"Could not find user with id: {user.Id}.");

            appUser.LastUpdatedBy = user;
            appUser.LastUpdatedDate = UtcTimestamp.Now;

            if (!String.IsNullOrEmpty(appUser.SignatureSvgSecretId))
            {
                AddAuditHistory(appUser, nameof(appUser.SignatureSvgSecretId), null, appUser.SignatureSvgSecretId);
                appUser.SignatureSvgSecretId = null;
                await _appUserRepo.UpdateAsync(appUser);
            }

            await _appUserRepo.UpdateAsync(appUser);

            return InvokeResult.Success;
        }

        public async Task<InvokeResult> ClearUserSvgInitialsAsync(EntityHeader user)
        {
            var appUser = await _appUserRepo.FindByIdAsync(user.Id);
            if (appUser == null)
                return InvokeResult.FromError($"Could not find user with id: {user.Id}.");

            appUser.LastUpdatedBy = user;
            appUser.LastUpdatedDate = UtcTimestamp.Now;

            if (!String.IsNullOrEmpty(appUser.InitialsImageSvgSecretId))
            {
                AddAuditHistory(appUser, nameof(appUser.InitialsImageSvgSecretId), null, appUser.InitialsImageSvgSecretId);
                appUser.InitialsImageSvgSecretId = null;
                await _appUserRepo.UpdateAsync(appUser);
            }

            return InvokeResult.Success;
        }

        public static bool IsValidEmail(string email)
        {
            var trimmedEmail = email.Trim();

            if (trimmedEmail.EndsWith("."))
            {
                return false; // suggested by @TK-421
            }
            try
            {
                var addr = new System.Net.Mail.MailAddress(email);
                return addr.Address == trimmedEmail;
            }
            catch
            {
                return false;
            }
        }

        public Task<InvokeResult<AppUser>> UpdateBasicInformationAsync(BasicUserInfo basicInfo, EntityHeader org, EntityHeader user)
            => CompleteRegistrationProfileAsync(basicInfo, org, user);

        public async Task<InvokeResult> UpdateProfileAsync(UserProfileUpdate profile, EntityHeader org, EntityHeader user)
        {
            if (profile == null || String.IsNullOrWhiteSpace(profile.FirstName) || String.IsNullOrWhiteSpace(profile.LastName))
                return InvokeResult.FromError("First name and last name are required.");

            if (String.IsNullOrEmpty(user?.Id))
                return InvokeResult.FromError("An authenticated user is required.");

            var appUser = await _appUserRepo.FindByIdAsync(user.Id);
            if (appUser == null)
                return InvokeResult.FromError("Could not find the current user.");

            await AuthorizeAsync(appUser, AuthorizeResult.AuthorizeActions.Update, user, org);
            ApplyProfileNames(appUser, profile.FirstName.Trim(), profile.LastName.Trim());
            await SaveProfileAndRefreshLoginAsync(appUser);
            return InvokeResult.Success;
        }

        private static void ApplyProfileNames(AppUser appUser, string firstName, string lastName)
        {
            if (!String.IsNullOrEmpty(firstName)) appUser.FirstName = firstName;
            if (!String.IsNullOrEmpty(lastName)) appUser.LastName = lastName;
        }

        private async Task SaveProfileAndRefreshLoginAsync(AppUser appUser)
        {
            await _appUserRepo.UpdateAsync(appUser);
            await _signInManager.RefreshUserLoginAsync(appUser);
        }

        public async Task<InvokeResult<AppUser>> CompleteRegistrationProfileAsync(BasicUserInfo basicInfo, EntityHeader org, EntityHeader user)
        {
            if(basicInfo == null) throw new ArgumentNullException(nameof(basicInfo));

            var appUser = await _appUserRepo.FindByIdAsync(user.Id);
            if(appUser == null) return InvokeResult<AppUser>.FromError($"Could not find user with id: {user.Id}.");

            if (!String.IsNullOrEmpty(basicInfo.Email) && appUser.Email.ToUpperInvariant() != basicInfo.Email.ToUpperInvariant())
            {
                var existinguser = await _appUserRepo.FindByEmailAsync(basicInfo.Email);
                if(existinguser != null)
                {
                    return InvokeResult<AppUser>.FromError($"Email {basicInfo.Email} is already in use by another user.");
                }
                appUser.Email = basicInfo.Email.ToUpperInvariant();
            }

            ApplyProfileNames(appUser, basicInfo.FirstName, basicInfo.LastName);
            if(!string.IsNullOrEmpty(basicInfo.PhoneNumber)) appUser.PhoneNumber = basicInfo.PhoneNumber;

            var errs = new List<ErrorMessage>();
            if (String.IsNullOrEmpty(appUser.Email)) errs.Add(new ErrorMessage(nameof(appUser.Email), "Email is required."));
            if (String.IsNullOrEmpty(appUser.FirstName)) errs.Add(new ErrorMessage(nameof(appUser.FirstName), "First Name is required."));
            if (String.IsNullOrEmpty(appUser.LastName)) errs.Add(new ErrorMessage(nameof(appUser.LastName), "Last Name is required."));

            if(!String.IsNullOrEmpty(appUser.Email) && !IsValidEmail(appUser.Email)) errs.Add(new ErrorMessage(nameof(appUser.Email), "Email must be in a valid format."));

            var getLinkResult = await _userRedirectServices.IdentityDefaultRedirectAsync(appUser);
            if(!getLinkResult.Successful)
            {
                return InvokeResult<AppUser>.FromInvokeResult(getLinkResult.ToInvokeResult());
            }

            _adminLogger.Trace($"{this.Tag()} - Updating basic information", basicInfo.FirstName.ToKVP("first"), basicInfo.LastName.ToKVP("last"), basicInfo.Email.ToKVP("email"), basicInfo.PhoneNumber.ToKVP("phone"));

            await SaveProfileAndRefreshLoginAsync(appUser);
            // Make sure we update after getting the link, as the link generation relies on the email being set correctly.

            return InvokeResult<AppUser>.Create(appUser, getLinkResult.Result);
        }

        public async Task<InvokeResult<AppUser>> ValidateEmailTokenAsync(string userId, string token)
        {
            var appUser = await _appUserRepo.FindByIdAsync(userId);
            if (appUser == null) return InvokeResult<AppUser>.FromError($"Could not find user with id: {userId}.");

            var result = await _userManager.ConfirmEmailAsync(appUser, token);
            if(!result.Successful)
            { 
                return InvokeResult<AppUser>.FromInvokeResult(result.ToInvokeResult());
            }

            appUser.EmailConfirmed = true;
            appUser.VerifyEmailSentTimeStamp = null;

            var getLinkResult = await _userRedirectServices.IdentityDefaultRedirectAsync(appUser);  
            if(!getLinkResult.Successful)
            {
                await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.EmailConfirmFailed, appUser, errors: $"Failed to get redirect link after confirming email for user with id: {userId}.");
                return InvokeResult<AppUser>.FromInvokeResult(getLinkResult.ToInvokeResult());
            }

            await _appUserRepo.UpdateAsync(appUser);

            await _signInManager.RefreshUserLoginAsync(appUser);
            return InvokeResult<AppUser>.Create(appUser, getLinkResult.Result);
        }

        public async Task<InvokeResult> UpdateUserAsync(UserInfo user, EntityHeader org, EntityHeader updatedByUser)
        {
            var appUser = await _appUserRepo.FindByIdAsync(user.Id);

            if (!string.IsNullOrEmpty(user.EmailSignature)) appUser.EmailSignature = user.EmailSignature;
            if (!String.IsNullOrEmpty(user.FirstName)) appUser.FirstName = user.FirstName;
            if (!String.IsNullOrEmpty(user.LastName)) appUser.LastName = user.LastName;
            if (!String.IsNullOrEmpty(user.PhoneNumber))
            {
                appUser.PhoneNumber = user.PhoneNumber;
                appUser.PhoneNumberConfirmed = true;
            }

            if ((user.ProfileImageUrl != null)) appUser.ProfileImage = user.ProfileImageUrl;

            if (!String.IsNullOrEmpty(user.Ssn))
            {
                if (user.Id != updatedByUser.Id)
                    await AuthorizeFinanceAdminAsync(updatedByUser, org, $"{nameof(UpdateUserAsync)}_Update_SSN_For_Other_User", user.Id);

                if (appUser.SsnSecretId != null)
                    await _secureStorage.RemoveUserSecretAsync(user.ToEntityHeader(), appUser.SsnSecretId);

                var result = await _secureStorage.AddUserSecretAsync(user.ToEntityHeader(), user.Ssn);
                if (!result.Successful)
                    return result.ToInvokeResult();


                appUser.SsnSecretId = result.Result;
            }

            appUser.ShowWelcome = user.ShowWelcome;
            appUser.Notes = user.Notes;
            appUser.LastUpdatedBy = updatedByUser;
            appUser.LastUpdatedDate = UtcTimestamp.Now;

            if (!String.IsNullOrEmpty(user.TeamsAccountName))
            {
                appUser.TeamsAccountName = user.TeamsAccountName;
            }

            if (appUser.IsSystemAdmin != user.IsSystemAdmin)
            {
                var updateByAppUser = await GetUserByIdAsync(updatedByUser.Id, org, updatedByUser);
                if (updateByAppUser == null)
                {
                    return InvokeResult.FromError($"Could not find updating user with id: {updateByAppUser.Id}.");
                }

                if (!updateByAppUser.IsSystemAdmin)
                {
                    _adminLogger.AddCustomEvent(Core.PlatformSupport.LogLevel.Error, "UserServicesController_UpdateUserAsync", UserAdminErrorCodes.AuthNotSysAdmin.Message);
                    return InvokeResult.FromErrors(UserAdminErrorCodes.AuthNotSysAdmin.ToErrorMessage());
                }
                appUser.IsSystemAdmin = user.IsSystemAdmin;
                appUser.IsAppBuilder = user.IsAppBuilder;
                appUser.IsOrgAdmin = user.IsOrgAdmin;
                appUser.IsRuntimeuser = user.IsRuntimeUser;
                appUser.IsUserDevice = user.IsUserDevice;
            }

            ValidationCheck(appUser, Actions.Update);

            await AuthorizeAsync(appUser, AuthorizeResult.AuthorizeActions.Update, updatedByUser, org);

            await _appUserRepo.UpdateAsync(appUser);

            ClearUserSummaryFororgAsync(user.CurrentOrganization.Id, org, updatedByUser);

            return InvokeResult.Success;
        }

        public async Task<InvokeResult<PaymentAccounts>> GetPaymentAccountsAsync(string userId, EntityHeader org, EntityHeader user)
        {
            var appUser = await _appUserRepo.FindByIdAsync(userId);
            var paymentAccount = new PaymentAccounts();

            if (user.Id != userId)
                await AuthorizeFinanceAdminAsync(user, org, $"{nameof(UpdateUserAsync)}_GetPaymentAccountsAsync_Other_User", user.Id);

            if (!string.IsNullOrEmpty(appUser.PaymentAccount1Secureid))
            {
                var result = await _secureStorage.GetSecretAsync(org, appUser.PaymentAccount1Secureid, user);
                if (!result.Successful) return InvokeResult<PaymentAccounts>.FromInvokeResult(result.ToInvokeResult());
                paymentAccount.PaymentAccount1 = result.Result;
            }

            if (!string.IsNullOrEmpty(appUser.PaymentAccount2Secureid))
            {
                var result = await _secureStorage.GetSecretAsync(org, appUser.PaymentAccount2Secureid, user);
                if (!result.Successful) return InvokeResult<PaymentAccounts>.FromInvokeResult(result.ToInvokeResult());
                paymentAccount.PaymentAccount2 = result.Result;
            }

            if (!string.IsNullOrEmpty(appUser.RoutingAccount1SecureId))
            {
                var result = await _secureStorage.GetSecretAsync(org, appUser.RoutingAccount1SecureId, user);
                if (!result.Successful) return InvokeResult<PaymentAccounts>.FromInvokeResult(result.ToInvokeResult());
                paymentAccount.RoutingAccount1 = result.Result;
            }

            if (!string.IsNullOrEmpty(appUser.RoutingAccount2SecureId))
            {
                var result = await _secureStorage.GetSecretAsync(org, appUser.RoutingAccount2SecureId, user);
                if (!result.Successful) return InvokeResult<PaymentAccounts>.FromInvokeResult(result.ToInvokeResult());
                paymentAccount.RoutingAccount2 = result.Result;
            }

            return InvokeResult<PaymentAccounts>.Create(paymentAccount);
        }

        public async Task<InvokeResult> UpdatePaymentAccountsAsync(string userId, PaymentAccounts accounts, EntityHeader org, EntityHeader user)
        {
            if (user.Id != userId)
                await AuthorizeFinanceAdminAsync(user, org, $"{nameof(UpdateUserAsync)}_UpdatePaymentAccountsAsync_Other_User", user.Id);

            if (accounts == null)
                throw new ArgumentNullException(nameof(accounts));

            var appUser = await _appUserRepo.FindByIdAsync(userId);

            if (appUser == null)
                throw new RecordNotFoundException(nameof(appUser), userId);

            if (!string.IsNullOrEmpty(accounts.PaymentAccount1))
            {
                var result = await _secureStorage.AddSecretAsync(org, accounts.PaymentAccount1);
                if (!result.Successful) return result.ToInvokeResult();
                appUser.PaymentAccount1Secureid = result.Result;
            }

            if (!string.IsNullOrEmpty(accounts.PaymentAccount2))
            {
                var result = await _secureStorage.AddSecretAsync(org, accounts.PaymentAccount2);
                if (!result.Successful) return result.ToInvokeResult();
                appUser.PaymentAccount2Secureid = result.Result;
            }

            if (!string.IsNullOrEmpty(accounts.RoutingAccount1))
            {
                var result = await _secureStorage.AddSecretAsync(org, accounts.RoutingAccount1);
                if (!result.Successful) return result.ToInvokeResult();
                appUser.RoutingAccount1SecureId = result.Result;
            }

            if (!string.IsNullOrEmpty(accounts.RoutingAccount2))
            {
                var result = await _secureStorage.AddSecretAsync(org, accounts.RoutingAccount2);
                if (!result.Successful) return result.ToInvokeResult();
                appUser.RoutingAccount2SecureId = result.Result;
            }

            ValidationCheck(appUser, Actions.Update);

            await AuthorizeAsync(appUser, AuthorizeResult.AuthorizeActions.Update, user, org);

            await _appUserRepo.UpdateAsync(appUser);

            return InvokeResult.Success;
        }

        public async Task<InvokeResult> SetApprovedAsync(string userId, EntityHeader org, EntityHeader approvingUser)
        {
            await AuthorizeAsync(approvingUser, org, "SetApporvedStatus", userId);

            var appUser = await GetUserByIdAsync(approvingUser.Id, org, approvingUser);
            if (appUser == null)
            {
                return InvokeResult.FromError($"Could not find approving user with id: {approvingUser.Id}.");
            }

            if (appUser.CurrentOrganization.Id != org.Id)
            {
                return InvokeResult.FromError("Org Mismatch on current user.");
            }

            if (!appUser.IsOrgAdmin)
            {
                return InvokeResult.FromError("Must be an org admin to automically approve a user.");
            }



            var user = await _appUserRepo.FindByIdAsync(userId);
            user.EmailConfirmed = true;
            user.PhoneNumberConfirmed = true;
            user.IsAccountDisabled = false;

            var fullOrg = await _orgManager.GetOrganizationAsync(org.Id, org, approvingUser);

            user.CurrentOrganization = fullOrg.CreateSummary();

            await _appUserRepo.UpdateAsync(user);

            await LogEntityActionAsync(userId, typeof(AppUser).Name, "Auto Approved", org, approvingUser);
            await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.ManualApproveUser, userId, appUser.UserName, appUser.CurrentOrganization?.Id, appUser.CurrentOrganization?.Text);

            return InvokeResult.Success;
        }

        public async Task<InvokeResult> DisableAccountAsync(string userId, EntityHeader org, EntityHeader adminUser)
        {
            await AuthorizeAsync(adminUser, org, "DisabledUser", userId);

            var appUser = await GetUserByIdAsync(adminUser.Id, org, adminUser);
            if (appUser == null)
            {
                return InvokeResult.FromError($"Could not find admin user with id: {adminUser.Id}.");
            }

            if (appUser.CurrentOrganization.Id != org.Id)
            {
                return InvokeResult.FromError("Org Mismatch on current user.");
            }

            if (!appUser.IsOrgAdmin)
            {
                return InvokeResult.FromError("Must be an org admin to disable a user.");
            }

            var user = await _appUserRepo.FindByIdAsync(userId);
            user.IsAccountDisabled = true;
            await _appUserRepo.UpdateAsync(user);
            await LogEntityActionAsync(userId, typeof(AppUser).Name, "Disabe User Account", org, adminUser);
            await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.DisableUser, appUser.UserName, appUser.CurrentOrganization?.Id, appUser.CurrentOrganization?.Text);

            return InvokeResult.Success;
        }

        public async Task<ListResponse<UserInfoSummary>> GetDeviceUsersAsync(string deviceRepoId, EntityHeader org, EntityHeader user, ListRequest listRequest)
        {
            await AuthorizeAsync(user, org, "GetDeviceUsersAsync", deviceRepoId);

            return await _appUserRepo.GetDeviceUsersAsync(deviceRepoId, listRequest);
        }

        public async Task<ListResponse<UserInfoSummary>> GetAllUsersAsync(EntityHeader org, EntityHeader user, ListRequest listRequest)
        {
            await AuthorizeAsync(user, org, "GetAllUsersAsync", nameof(AppUser));

            return await _appUserRepo.GetAllUsersAsync(listRequest);
        }

        public async Task<ListResponse<UserInfoSummary>> GetActiveUsersAsync(EntityHeader org, EntityHeader user, ListRequest listRequest)
        {
            await AuthorizeAsync(user, org, "GetAllUsersAsync", nameof(AppUser));

            return await _appUserRepo.GetActiveUsersAsync(listRequest);
        }

        public async Task<InvokeResult> SetEndUserContactAsCustomerAdminAsync(string contactAppUserId, EntityHeader customer, EntityHeader org, EntityHeader user)
        {
            var customerAdminUser = await _appUserRepo.FindByIdAsync(user.Id);
            if (customerAdminUser.Customer?.Id != customer.Id)
                throw new NotAuthenticatedException("Customer Mismatch");

            if (!customerAdminUser.IsCustomerAdmin)
                throw new NotAuthenticatedException("User must be customer admin user to enable another user customer admin role");

            var appUser = await _appUserRepo.FindByIdAsync(contactAppUserId);

            if (!appUser.IsCustomerAdmin)
                return InvokeResult.FromError($"User {appUser.Name} is already a customer admin, no need to set the role.");

            appUser.IsCustomerAdmin = true;
            appUser.LastUpdatedBy = user;
            appUser.LastUpdatedDate = UtcTimestamp.Now;
            appUser.AuditHistory.Add(new EntityChangeSet()
            {
                ChangeDate = appUser.LastUpdatedDate,
                ChangedBy = user,
                Changes = new List<EntityChange>()
                  {
                      new EntityChange()
                      {
                         Field = nameof(AppUser.Customer),
                         NewValue = true.ToString(),
                         OldValue = false.ToString(),
                         Notes = "Enabled contact as a end user/customer admin."
                      },
                  }
            });

            await _appUserRepo.UpdateAsync(appUser);


            return InvokeResult.Success;
        }

        public async Task<InvokeResult> ClearEndUserContactAsCustomerAdminAsync(string contactAppUserId, EntityHeader customer, EntityHeader org, EntityHeader user)
        {
            var customerAdminUser = await _appUserRepo.FindByIdAsync(user.Id);
            if (customerAdminUser.Customer?.Id != customer.Id)
                throw new NotAuthenticatedException("Customer Mismatch");

            if(!customerAdminUser.IsCustomerAdmin)
                throw new NotAuthenticatedException("User must be customer admin user to disabled another user customer admin role");

            var appUser = await _appUserRepo.FindByIdAsync(contactAppUserId);
            if(appUser.Customer?.Id != customer.Id)
                throw new NotAuthenticatedException("Customer Mismatch");

            if(!appUser.IsCustomerAdmin)
                return InvokeResult.FromError($"User {appUser.Name} is not a customer admin, can not remove customer admin role.");

            appUser.IsCustomerAdmin = false;
            appUser.LastUpdatedBy = user;
            appUser.LastUpdatedDate = UtcTimestamp.Now;
            appUser.AuditHistory.Add(new EntityChangeSet()
            {
                ChangeDate = appUser.LastUpdatedDate,
                ChangedBy = user,
                Changes = new List<EntityChange>()
                  {
                      new EntityChange()
                      {
                         Field = nameof(AppUser.Customer),
                         NewValue = false.ToString(),
                         OldValue = true.ToString(),
                         Notes = "disable contact as a end user/customer admin."
                      },
                  }
            });

            await _appUserRepo.UpdateAsync(appUser);

            return InvokeResult.Success;
        }

        public async Task<InvokeResult<AppUser>> UpdateAppUserCompanyContactAsync(string userId, EntityHeader customer, EntityHeader contact, bool isCustomerAdmin, EntityHeader org, EntityHeader user)
        {
            var appUser = await _appUserRepo.FindByIdAsync(userId);

            appUser.IsCustomerAdmin = true;
            appUser.Customer = customer;
            appUser.CustomerContact = contact;
            appUser.LastUpdatedBy = user;
            appUser.LastUpdatedDate = UtcTimestamp.Now;
            appUser.AuditHistory.Add(new EntityChangeSet()
            {
                ChangeDate = appUser.LastUpdatedDate,
                ChangedBy = user,
                Changes = new List<EntityChange>()
                  {
                      new EntityChange()
                      {
                         Field = nameof(AppUser.Customer),
                         NewValue = customer?.Id,
                         OldValue = appUser.Customer?.Id
                      },
                      new EntityChange()
                      {
                          Field = nameof(AppUser.CustomerContact),
                          NewValue = contact?.Id,
                          OldValue = appUser.CustomerContact?.Id
                      },
                      new EntityChange()
                      {
                          Field = nameof(AppUser.IsCustomerAdmin),
                          NewValue = contact?.Id,
                          OldValue = "?"
                      },
                  }
            });

            await _appUserRepo.UpdateAsync(appUser);

            var orgUser = await _orgUserRepo.GetOrgUserAsync(org.Id, userId);
            orgUser.Customer = customer.Text;
            orgUser.CustomerId = customer.Id;
            orgUser.CustomerContact = contact.Text;
            orgUser.CustomerContactId = contact.Id;
            await _orgUserRepo.UpdateOrgUserAsync(orgUser);
            return InvokeResult<AppUser>.Create(appUser);
        }

        public async Task<ListResponse<UserInfoSummary>> GetAllUsersAsync(bool? emailConfirmed, bool? smsConfirmed, EntityHeader org, EntityHeader user, ListRequest listRequest)
        {
            var appUser = await _appUserRepo.FindByIdAsync(user.Id);

            if (!appUser.IsSystemAdmin) // Eventually if we need to delete all the data && ((org.Id != orgId) || (org.Id == orgId && !appUser.IsOrgAdmin)))
            {
                //throw new NotAuthorizedException("Must be system admin or belong to the org and be an org admin for the org that is to be deleted, neither of these are the case.");
                throw new NotAuthorizedException("Must be a system admin to check for billing records.");
            }

            await AuthorizeAsync(user, org, "GetAllUsersAsync", nameof(AppUser));

            return await _appUserRepo.GetAllUsersAsync(listRequest, emailConfirmed, smsConfirmed);
        }

        public async Task<ListResponse<UserInfoSummary>> GetUsersWithoutOrgsAsync(EntityHeader user, ListRequest listRequest)
        {
            var appUser = await _appUserRepo.FindByIdAsync(user.Id);

            if (!appUser.IsSystemAdmin) // Eventually if we need to delete all the data && ((org.Id != orgId) || (org.Id == orgId && !appUser.IsOrgAdmin)))
            {
                //throw new NotAuthorizedException("Must be system admin or belong to the org and be an org admin for the org that is to be deleted, neither of these are the case.");
                throw new NotAuthorizedException("Must be a system admin to check for billing records.");
            }

            return await _appUserRepo.GetUsersWithoutOrgsAsync(listRequest);
        }

        public async Task<AppUser> AssociateExternalLoginAsync(string userId, ExternalLogin external, EntityHeader user)
        {
            if (userId != user.Id)
            {
                throw new NotAuthorizedException("User Id Mis-Match.");
            }

            if (!String.IsNullOrEmpty(external.OAuthToken))
            {
                var result = await _secureStorage.AddSecretAsync(user, external.OAuthToken);
                external.OAuthTokenSecretId = result.Result;
                external.OAuthToken = String.Empty;
            }

            if (!String.IsNullOrEmpty(external.OAuthTokenVerifier))
            {
                var result = await _secureStorage.AddSecretAsync(user, external.OAuthTokenVerifier);
                external.OAuthTokenVerifierSecretId = result.Result;
                external.OAuthTokenVerifier = String.Empty;
            }

            return await _appUserRepo.AssociateExternalLoginAsync(userId, external);
        }

        public async Task<InvokeResult<AppUser>> RemoveExternalLoginAsync(string userId, string externalLoginId, EntityHeader user)
        {
            if (userId != user.Id)
            {
                throw new NotAuthorizedException("User Id Mis-Match.");
            }

            await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.OAuthRemoveUserLogin, user.Id, user.Text);

            return InvokeResult<AppUser>.Create(await _appUserRepo.RemoveExternalLoginAsync(userId, externalLoginId));
        }


        public async Task<ExternalLogin> PopulateExternalLoginSecretsAsync(string userId, ExternalLogin external, EntityHeader user)
        {
            if (!String.IsNullOrEmpty(external.OAuthTokenSecretId))
            {
                var result = await _secureStorage.GetSecretAsync(user, external.OAuthTokenSecretId, user);
                external.OAuthToken = result.Result;
            }

            if (!String.IsNullOrEmpty(external.OAuthTokenVerifierSecretId))
            {
                var result = await _secureStorage.GetSecretAsync(user, external.OAuthTokenVerifierSecretId, user);
                external.OAuthTokenVerifier = result.Result;
            }

            return external;
        }


        public Task<AppUser> GetUserByExternalLoginAsync(ExternalLoginTypes loginType, string id)
        {
            return _appUserRepo.GetUserByExternalLoginAsync(loginType, id);
        }

        public async Task<InvokeResult> AddMediaResourceAsync(string userId, EntityHeader mediaResource, EntityHeader org, EntityHeader updatedByUser)
        {
            var user = await _appUserRepo.FindByIdAsync(userId);
            await AuthorizeAsync(user, AuthorizeResult.AuthorizeActions.Update, updatedByUser, org, nameof(AppUserManager.AddMediaResourceAsync));
            user.MediaResources.Add(mediaResource);
            await _appUserRepo.UpdateAsync(user);

            return InvokeResult.Success;
        }

        public async Task<InvokeResult<AppUser>> AcceptTermsAndConditionsAsync(string ipAddress, EntityHeader org, EntityHeader userEH)
        {
            var user = await _appUserRepo.FindByIdAsync(userEH.Id);
            await AuthorizeAsync(user, AuthorizeResult.AuthorizeActions.Update, userEH, org, nameof(AppUserManager.AcceptTermsAndConditionsAsync));
            user.TermsAndConditionsAccepted = true;
            user.TermsAndConditionsAcceptedDateTime = UtcTimestamp.Now;
            user.TermsAndConditionsAcceptedIPAddress = ipAddress;
            await _appUserRepo.UpdateAsync(user);

            await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.AcceptTermsAndConditions, userEH.Id, userEH.Text, extras: $"ip:{ipAddress}");

            return InvokeResult<AppUser>.Create(user);
        }

        public async Task<InvokeResult<string>> GetUserSSNAsync(string userId, EntityHeader org, EntityHeader user)
        {
            if (user.Id != userId)
                await AuthorizeFinanceAdminAsync(user, org, $"{nameof(UpdateUserAsync)}_Get_SSN_For_Other_User", user.Id);

            var appUser = await _appUserRepo.FindByIdAsync(userId);
            if (appUser == null)
                return InvokeResult<string>.FromError($"Could not find user with id: {user.Id}");

            if (String.IsNullOrEmpty(appUser.SsnSecretId))
                return InvokeResult<string>.FromError($"{appUser.Name} does not have a SSN stored.");

            return await _secureStorage.GetUserSecretAsync(appUser.ToEntityHeader(), appUser.SsnSecretId);
        }

        public async Task<InvokeResult> MarkUserViewedSystemSerialIndex(int idx, EntityHeader org, EntityHeader user)
        {
            var appUser = await _userManager.FindByIdAsync(user.Id);
            appUser.ViewedSystemNotificationIndex = idx;
            await _userManager.UpdateAsync(appUser);
            return InvokeResult.Success;
        }

        public async Task<InvokeResult> AddPushNotificationChannel(string userId, PushNotificationChannel channel, EntityHeader org, EntityHeader user)
        {
            var appUser = await _userManager.FindByIdAsync(userId);
            await AuthorizeAsync(user, org, "Add Push Notification Channel", userId);
            
            if (!appUser.PushNotificationChannels.Any(pn => pn.Token == channel.Token))
            {
                appUser.PushNotificationChannels.Add(channel);
                await _userManager.UpdateAsync(appUser);
            }

            return InvokeResult.Success;
        }

        public async Task<InvokeResult> RemovePushNotificationChannel(string userId, PushNotificationChannel channel, EntityHeader org, EntityHeader user)
        {
            var appUser = await _userManager.FindByIdAsync(userId);
            await AuthorizeAsync(user, org, "Remvoe Push Notification Channel", userId);

            var existingChannel = appUser.PushNotificationChannels.FirstOrDefault(pn => pn.Token == channel.Token);
            if(existingChannel != null)
            {
                appUser.PushNotificationChannels.Remove(existingChannel);
                await _userManager.UpdateAsync(appUser);
            }

            return InvokeResult.Success;
        }

        public async Task<ListResponse<UserInfoSummary>> SearchUsersAsync(string eamil, string firstName, string lastName, EntityHeader org, EntityHeader user, ListRequest listRequest)
        {
            var appUser = await _userManager.FindByIdAsync(user.Id);
            if (!appUser.IsSystemAdmin)
                throw new NotAuthorizedException("Must be a system admin to do a global search of users.");

            return await _appUserRepo.SearchUsersAsync(firstName,lastName, eamil, listRequest); 
        }    }
}