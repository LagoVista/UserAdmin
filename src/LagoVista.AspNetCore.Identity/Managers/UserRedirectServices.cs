using LagoVista.AspNetCore.Identity.Managers;
using LagoVista.Core;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Validation;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.UserAdmin.Interfaces;
using LagoVista.UserAdmin.Interfaces.Managers;
using LagoVista.UserAdmin.Interfaces.Repos.Orgs;
using LagoVista.UserAdmin.Models.Resources;
using LagoVista.UserAdmin.Models.Users;
using LagoVista.UserAdmin.Resources;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using RingCentral;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace LagoVista.UserAdmin.Managers
{
    public class UserRedirectServices : IUserRedirectServices
    {
        private readonly IAppConfig _appConfig;
        private readonly IAdminLogger _adminLogger;
        private readonly IAuthenticationLogManager _authLogMgr;
        private readonly IEmailSender _emailSender;
        private readonly IInviteUserRepo _inviteRepo;
        private readonly SignInManager<AppUser> _signInManager;
        private readonly UserManager<AppUser> _aspNetUserManager;

        private readonly LagoVista.UserAdmin.Interfaces.Repos.Account.IPendingIdentityRepo _deliveryIdentities;

        public UserRedirectServices(UserManager<AppUser> userManager, IAppConfig appConfig, IEmailSender emailSender, IInviteUserRepo inviteRepo,
                                    SignInManager<AppUser> signinManager, IAdminLogger adminLogger,IAuthenticationLogManager authLogMgr, LagoVista.UserAdmin.Interfaces.Repos.Account.IPendingIdentityRepo deliveryIdentities = null)
        {
            _deliveryIdentities = deliveryIdentities;
            _appConfig = appConfig ?? throw new ArgumentNullException(nameof(appConfig));
            _aspNetUserManager = userManager ?? throw new ArgumentNullException(nameof(userManager));
            _adminLogger = adminLogger ?? throw new ArgumentNullException(nameof(adminLogger));
            _authLogMgr = authLogMgr ?? throw new ArgumentNullException(nameof(authLogMgr));
            _emailSender = emailSender ?? throw new ArgumentNullException(nameof(emailSender));
            _signInManager = signinManager ?? throw new ArgumentNullException(nameof(signinManager));   
            _inviteRepo = inviteRepo ?? throw new ArgumentNullException(nameof(inviteRepo));
        }

        private String GetWebURI()
        {
            var environment = _appConfig.WebAddress;
            if (_appConfig.WebAddress.ToLower().Contains("api"))
            {
                switch (_appConfig.Environment)
                {
                    case Environments.Development: environment = "https://dev.nuviot.com"; break;
                    case Environments.Testing: environment = "https://test.nuviot.com"; break;
                    case Environments.Beta: environment = "https://qa.nuviot.com"; break;
                    case Environments.Staging: environment = "https://stage.nuviot.com"; break;
                    case Environments.Production: environment = "https://www.nuviot.com"; break;
                }
            }

            return environment;
        }


        public async Task<InvokeResult<string>> SendConfirmationEmailAsync(AppUser appUser, string confirmSubject = "", string confirmBody = "", string appName = "", string logoFile = "")
        {
            var userHeader = appUser.ToEntityHeader();

            try
            {
                var token = await _aspNetUserManager.GenerateEmailConfirmationTokenAsync(appUser);
                var tokenBytes = Encoding.UTF8.GetBytes(token);
                var code = WebEncoders.Base64UrlEncode(tokenBytes);

                await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.SendingEmailConfirm, userId: userHeader.Id, userName: userHeader.Text);

                var callbackUrl = $"{GetWebURI()}{CommonLinks.EmailVerificationConfirm}?p={appUser.Id}&c={code}";
                var mobileCallbackUrl = $"nuviot:confirmemail/?userId={appUser.Id}&code={code}";

                var subject = String.IsNullOrEmpty(confirmSubject) ? UserAdminResources.Email_Verification_Subject.Replace("[APP_NAME]", _appConfig.AppName) : confirmSubject;
                var body = String.IsNullOrEmpty(confirmBody) ? UserAdminResources.Email_Verification_Body.Replace("[CALLBACK_URL]", callbackUrl).Replace("[MOBILE_CALLBACK_URL]", mobileCallbackUrl) :
                                        confirmBody.Replace("[CALLBACK_URL]", callbackUrl).Replace("[MOBILE_CALLBACK_URL]", mobileCallbackUrl);

                // Never dispatch mail for the reserved DEV fixture address.
                var synthetic = _appConfig.Environment == Environments.Development &&
                    String.Equals(appUser.Id, "30458D0723764ACDBB10DA73AD98D088", StringComparison.OrdinalIgnoreCase);
                if (synthetic && !String.Equals(appUser.Email, "DEVTEST1@SOFTWARE-LOGISTICS.COM", StringComparison.OrdinalIgnoreCase))
                    return InvokeResult<string>.FromError("Synthetic email fixture mismatch.");

                if (!synthetic && _appConfig.Environment == Environments.Development &&
                    String.Equals(appUser.Email, "DEVTEST1@SOFTWARE-LOGISTICS.COM", StringComparison.OrdinalIgnoreCase))
                {
                    var identity = _deliveryIdentities == null ? null :
                        await _deliveryIdentities.GetResolvedRegistrationAsync(appUser.Email.ToLowerInvariant(), appUser.Id);
                    const string prefix = "APTIX DEV ";
                    if (identity == null || identity.IsDeleted == true ||
                        identity.RegisteredEmail != appUser.Email.ToLowerInvariant() ||
                        identity.FlowType != global::Security.Models.PendingIdentityFlowType.Passkey ||
                        identity.Status != global::Security.Models.PendingIdentityStatus.Resolved ||
                        String.IsNullOrWhiteSpace(appUser.Id) || identity.ResolutionTargetUserId != appUser.Id ||
                        String.IsNullOrWhiteSpace(identity.CorrelationId) ||
                        identity.OrgName?.StartsWith(prefix, StringComparison.Ordinal) != true ||
                        !Guid.TryParseExact(identity.OrgName.Substring(prefix.Length), "N", out _))
                        return InvokeResult<string>.FromError("Synthetic registration ownership mismatch.");
                    synthetic = true;
                }

                var result = synthetic ? InvokeResult.Success :
                    await _emailSender.SendAsync(appUser.Email, subject, body, _appConfig.SystemOwnerOrg, appUser.ToEntityHeader(), appName, logoFile);


                await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.SendEmailConfirmSuccess, userId: userHeader.Id, userName: userHeader.Text);
                if (result.Successful)
                {
                    appUser.VerifyEmailSentTimeStamp = DateTime.UtcNow.ToJSONString();
                    _adminLogger.Trace($"{this.Tag()} Success Sending Verification Email",
                        new KeyValuePair<string, string>("callbackLink", callbackUrl.Substring(0,20) + "**********"),
                        new KeyValuePair<string, string>("token", token.Substring(0,5) + "****"),
                        new KeyValuePair<string, string>("toUserId", appUser.Id),
                        new KeyValuePair<string, string>("toEmail", appUser.Email));             
                    await _signInManager.SignInAsync(appUser, true);

                    return InvokeResult<string>.Create(String.Empty);
                }
                else
                    return InvokeResult<string>.FromInvokeResult(result);

            }
            catch (Exception ex)
            {
                _adminLogger.AddException(this.Tag(), ex,
                   new KeyValuePair<string, string>("toUserId", appUser.Id),
                   new KeyValuePair<string, string>("toEmail", appUser.Email));

                await _authLogMgr.AddAsync(Models.Security.AuthLogTypes.SendEmailConfirmFailed, userId: userHeader.Id, userName: userHeader.Text, extras: ex.Message);

                return InvokeResult<string>.FromErrors(UserAdminErrorCodes.RegErrorSendingEmail.ToErrorMessage(), new ErrorMessage() { Message = ex.Message });
            }
        }

        public async Task<InvokeResult<string>> IdentityDefaultRedirectAsync(AppUser user, string defaultRedirect = null)
        {
            if (user == null) throw new ArgumentNullException(nameof(user));

            if (String.IsNullOrEmpty(user.Email) || String.IsNullOrEmpty(user.FirstName) || String.IsNullOrEmpty(user.LastName))
                return InvokeResult<string>.Create(CommonLinks.RegistrationCompleteProfile);

            if (!user.EmailConfirmed)
            {
                var sendConfirmResult = await SendConfirmationEmailAsync(user);
                if (sendConfirmResult.Successful)
                    return InvokeResult<string>.Create(CommonLinks.EmailVerificationSent);
                else
                    return sendConfirmResult.ToInvokeResult<string>();
            }

            var invites = user.PendingInviteIds.ToList();
            var remainingInviteIds = new List<string>();

            foreach (var pendingInviteId in invites)
            {
                var pendingInvite = await _inviteRepo.GetInvitationAsync(pendingInviteId);
                var shouldRemove = (pendingInvite == null || pendingInvite.Accepted || pendingInvite.Declined ||
                   pendingInvite.Status == Models.Orgs.Invitation.StatusTypes.Replaced || pendingInvite.Status == Models.Orgs.Invitation.StatusTypes.Revoked);

                if(!shouldRemove)
                    remainingInviteIds.Add(pendingInviteId);
            }

            user.PendingInviteIds = remainingInviteIds.ToArray();

            if (user.PendingInviteIds.Length == 1) return InvokeResult<string>.Create(CommonLinks.InvitationReview.Replace("{invitation-id}", user.PendingInviteIds.First()));
            else if (user.PendingInviteIds.Any()) return InvokeResult<string>.Create(CommonLinks.Invitations);

            if (user.CurrentOrganization == null) return InvokeResult<string>.Create(CommonLinks.OrganizationCreate);

            if (!String.IsNullOrEmpty(user.PendingRedirect)) return InvokeResult<string>.Create(user.PendingRedirect);
            if (!String.IsNullOrEmpty(user.CurrentOrganization?.HomePage)) return InvokeResult<string>.Create(user.CurrentOrganization?.HomePage);

            if (defaultRedirect != null) return InvokeResult<string>.Create(defaultRedirect);
            if (user.ShowWelcome) return InvokeResult<string>.Create(CommonLinks.HomeWelcome);
            return InvokeResult<string>.Create(CommonLinks.Home);
        }
    }
}