using LagoVista.AspNetCore.Identity.Managers;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Managers;
using LagoVista.Core.Validation;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.UserAdmin.Authentication;
using LagoVista.UserAdmin.Authentication.Flows;
using LagoVista.UserAdmin.Interfaces;
using LagoVista.UserAdmin.Interfaces.Managers;
using LagoVista.UserAdmin.Interfaces.Repos.Orgs;
using LagoVista.UserAdmin.Interfaces.Repos.Users;
using LagoVista.UserAdmin.Interfaces.Repos.Security;
using LagoVista.UserAdmin.Interfaces.Repos.Security.Passkeys;
using LagoVista.UserAdmin.Models.Security.Passkeys;
using LagoVista.Core.Models;
using LagoVista.UserAdmin.Models.Auth;
using LagoVista.UserAdmin.Models.Security;
using LagoVista.UserAdmin.Models.Users;
using LagoVista.UserAdmin.Resources;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;
using System;
using System.Linq;
using System.Threading.Tasks;
using AspNetSignInManager = Microsoft.AspNetCore.Identity.SignInManager<LagoVista.UserAdmin.Models.Users.AppUser>;
using LagoVistaSignInManager = LagoVista.AspNetCore.Identity.Managers.SignInManager;

namespace LagoVista.UserAdmin.Auth.Tests
{
    [TestFixture]
    [Category("AuthFlowProof")] // Deterministic in-process flow/handler/manager checks; no external service required.
    public class PasswordLoginFlowIntegrationTests
    {
        private const string SuccessEvidence = "auth|auth.test-binding.password-sign-in|auth.flow.password-sign-in|auth.transition.password-sign-in.success";
        private const string RejectedEvidence = "auth|auth.test-binding.password-sign-in|auth.flow.password-sign-in|auth.transition.password-sign-in.rejected";
        private const string LockedOutEvidence = "auth|auth.test-binding.password-sign-in|auth.flow.password-sign-in|auth.transition.password-sign-in.locked-out";
        private const string UserNotFoundEvents = "PasswordAuthenticationStarted|PasswordAuthUserNotFound";
        private const string InvalidCredentialsEvents = "PasswordAuthenticationStarted|PasswordAuthenticationFailed";
        private const string SuccessfulLoginEvents = "PasswordAuthenticationStarted|PasswordAuthenticationSucceeded";
        private const string LockedOutEvents = "PasswordAuthenticationStarted|PasswordAuthenticationFailed";

        [Test]
        [Property("AptixEvidence", RejectedEvidence)]
        [Property("AptixAuthEvents", UserNotFoundEvents)]
        [Property("AptixScenarioKey", "auth.scenario.password-sign-in.password-entry-sign-in-rejected")]
        public async Task UserNotFound_Should_ReturnSamePublicRejection_And_RecordStartedThenUserNotFound()
        {
            var harness = CreateHarness();
            harness.UserManager.Setup(manager => manager.FindByNameAsync("missing@example.com")).ReturnsAsync((AppUser)null);

            var result = await harness.FlowService.LoginWithPasswordAsync(CreateRequest("missing@example.com"));

            Assert.That(result.Successful, Is.False);
            Assert.That(result.Errors.Single().ErrorCode, Is.EqualTo(UserAdminErrorCodes.AuthInvalidCredentials.Code));
            Assert.That(result.Errors.Single().Message, Is.EqualTo(UserAdminErrorCodes.AuthInvalidCredentials.Message));
            Assert.That(harness.Log.Events.Select(evt => evt.Type), Is.EqualTo(new AuthLogTypes?[]
            {
                AuthLogTypes.PasswordAuthenticationStarted,
                AuthLogTypes.PasswordAuthUserNotFound
            }));
            Assert.That(harness.Log.Events.Last().UserName, Is.EqualTo("missing@example.com"));
            RecordProof(harness);
        }

        [Test]
        [Property("AptixEvidence", RejectedEvidence)]
        [Property("AptixAuthEvents", InvalidCredentialsEvents)]
        [Property("AptixScenarioKey", "auth.scenario.password-sign-in.password-entry-sign-in-rejected")]
        public async Task InvalidCredentials_Should_ReturnSamePublicRejection_And_RecordStartedThenFailed()
        {
            var harness = CreateHarness();
            var user = new AppUser("user@example.com", "test") { UserName = "user@example.com" };

            harness.UserManager.Setup(manager => manager.FindByNameAsync("user@example.com")).ReturnsAsync(user);
            harness.AspNetSignInManager.Setup(manager => manager.PasswordSignInAsync("user@example.com", "wrong-password", true, false)).ReturnsAsync(SignInResult.Failed);

            var result = await harness.FlowService.LoginWithPasswordAsync(CreateRequest("user@example.com", "wrong-password"));

            Assert.That(result.Successful, Is.False);
            Assert.That(result.Errors.Single().ErrorCode, Is.EqualTo(UserAdminErrorCodes.AuthInvalidCredentials.Code));
            Assert.That(result.Errors.Single().Message, Is.EqualTo(UserAdminErrorCodes.AuthInvalidCredentials.Message));
            Assert.That(harness.Log.Events.Select(evt => evt.Type), Is.EqualTo(new AuthLogTypes?[]
            {
                AuthLogTypes.PasswordAuthenticationStarted,
                AuthLogTypes.PasswordAuthenticationFailed
            }));
            Assert.That(harness.Log.Events.Last().Errors, Is.EqualTo("Likely invalid credentials."));
            RecordProof(harness);
        }

        [Test]
        [Property("AptixEvidence", LockedOutEvidence)]
        [Property("AptixAuthEvents", LockedOutEvents)]
        [Property("AptixScenarioKey", "auth.scenario.password-sign-in.password-entry-sign-in-locked-out")]
        public async Task LockedOut_Should_ReturnLockoutResult_And_RecordStartedThenFailed()
        {
            var harness = CreateHarness();
            var user = new AppUser("user@example.com", "test") { UserName = "user@example.com" };

            harness.UserManager.Setup(manager => manager.FindByNameAsync("user@example.com")).ReturnsAsync(user);
            harness.AspNetSignInManager.Setup(manager => manager.PasswordSignInAsync("user@example.com", "password", true, false)).ReturnsAsync(SignInResult.LockedOut);

            var result = await harness.FlowService.LoginWithPasswordAsync(CreateRequest("user@example.com"));

            Assert.That(result.Successful, Is.False);
            Assert.That(result.Errors.Single().ErrorCode, Is.EqualTo(UserAdminErrorCodes.AuthUserLockedOut.Code));
            Assert.That(harness.Log.Events.Select(evt => evt.Type), Is.EqualTo(new AuthLogTypes?[]
            {
                AuthLogTypes.PasswordAuthenticationStarted,
                AuthLogTypes.PasswordAuthenticationFailed
            }));
            Assert.That(harness.Log.Events.Last().Errors, Is.EqualTo("User is locked out."));
            RecordProof(harness);
        }

        [Test]
        [Property("AptixEvidence", SuccessEvidence)]
        [Property("AptixAuthEvents", SuccessfulLoginEvents)]
        [Property("AptixScenarioKey", "auth.scenario.password-sign-in.password-entry-sign-in-success")]
        public async Task SuccessfulLogin_Should_ReturnAuthenticated_And_RecordStartedThenSucceeded()
        {
            var harness = CreateHarness();
            var user = new AppUser("user@example.com", "test") { UserName = "user@example.com" };

            harness.UserManager.Setup(manager => manager.FindByNameAsync("user@example.com")).ReturnsAsync(user);
            harness.AspNetSignInManager.Setup(manager => manager.PasswordSignInAsync("user@example.com", "correct-password", true, false)).ReturnsAsync(SignInResult.Success);
            harness.AppUserRepo.Setup(repo => repo.UpdateAsync(user)).Returns(Task.CompletedTask);
            harness.RedirectServices.Setup(service => service.IdentityDefaultRedirectAsync(user, null)).ReturnsAsync(InvokeResult<string>.Create("/home"));

            var result = await harness.FlowService.LoginWithPasswordAsync(CreateRequest("user@example.com", "correct-password"));

            Assert.That(result.Successful, Is.True);
            Assert.That(result.Result.AuthenticationState, Is.EqualTo(AuthenticationResponseState.Authenticated));
            Assert.That(result.Result.RedirectPage, Is.EqualTo("/home"));
            Assert.That(harness.Log.Events.Select(evt => evt.Type), Is.EqualTo(new AuthLogTypes?[]
            {
                AuthLogTypes.PasswordAuthenticationStarted,
                AuthLogTypes.PasswordAuthenticationSucceeded
            }));
            Assert.That(harness.Log.Events.Last().UserId, Is.EqualTo(user.Id.Value));
            RecordProof(harness);
        }

        [Test]
        [Property("AptixEvidence", SuccessEvidence)]
        [Property("AptixAuthEvents", SuccessfulLoginEvents)]
        [Property("AptixScenarioKey", "auth.scenario.password-sign-in.no-organization")]
        public async Task SuccessfulLoginWithoutOrganization_Should_RecordLoginAndRedirectToOrganizationCreation()
        {
            var harness = CreateHarness(useRealRedirect: true);
            var user = ArrangeWithoutOrganization(harness, "correct-password", SignInResult.Success);
            harness.AppUserRepo.Setup(repo => repo.UpdateAsync(user)).Returns(Task.CompletedTask);

            var result = await harness.FlowService.LoginWithPasswordAsync(CreateRequest(user.UserName, "correct-password"));

            Assert.That(result.Successful, Is.True);
            Assert.That(result.Result.AuthenticationState, Is.EqualTo(AuthenticationResponseState.Authenticated));
            Assert.That(result.Result.RedirectPage, Is.EqualTo("/auth/organization/create"));
            Assert.That(user.LastLogin, Is.Not.Null.And.Not.Empty);
            Assert.That(user.CurrentOrganization, Is.Null);
            Assert.That(user.Organizations, Is.Empty);
            harness.AppUserRepo.Verify(repo => repo.UpdateAsync(user), Times.Once);
            Assert.That(harness.Log.Events.Last().UserId, Is.EqualTo(user.Id.Value));
            RecordProof(harness);
        }

        [Test]
        [Property("AptixEvidence", RejectedEvidence)]
        [Property("AptixAuthEvents", InvalidCredentialsEvents)]
        [Property("AptixScenarioKey", "auth.scenario.password-sign-in.password-entry-sign-in-rejected-no-org")]
        public async Task InvalidCredentialsWithoutOrganization_Should_RejectAndLeaveMembershipUnchanged()
        {
            var harness = CreateHarness(useRealRedirect: true);
            var user = ArrangeWithoutOrganization(harness, "wrong-password", SignInResult.Failed);
            var lastLogin = user.LastLogin;

            var result = await harness.FlowService.LoginWithPasswordAsync(CreateRequest(user.UserName, "wrong-password"));

            Assert.That(result.Successful, Is.False);
            Assert.That(result.Errors.Single().ErrorCode, Is.EqualTo(UserAdminErrorCodes.AuthInvalidCredentials.Code));
            Assert.That(result.Errors.Single().Message, Is.EqualTo(UserAdminErrorCodes.AuthInvalidCredentials.Message));
            Assert.That(user.LastLogin, Is.EqualTo(lastLogin));
            Assert.That(user.CurrentOrganization, Is.Null);
            Assert.That(user.Organizations, Is.Empty);
            harness.AppUserRepo.Verify(repo => repo.UpdateAsync(It.IsAny<AppUser>()), Times.Never);
            RecordProof(harness);
        }

        private static AppUser ArrangeWithoutOrganization(PasswordLoginHarness harness, string password, SignInResult outcome)
        {
            var user = new AppUser("user@example.com", "test")
            {
                UserName = "user@example.com",
                FirstName = "Test",
                LastName = "User",
                EmailConfirmed = true
            };
            Assert.That(user.CurrentOrganization, Is.Null);
            Assert.That(user.Organizations, Is.Empty);
            harness.UserManager.Setup(manager => manager.FindByNameAsync(user.UserName)).ReturnsAsync(user);
            harness.AspNetSignInManager.Setup(manager => manager.PasswordSignInAsync(user.UserName, password, true, false)).ReturnsAsync(outcome);
            return user;
        }

        [Test]
        [Property("AptixEvidence", "auth|auth.test-binding.password-sign-in|auth.flow.password-sign-in|auth.transition.password-sign-in.mfa-required")]
        [Property("AptixAuthEvents", "PasswordAuthenticationStarted")]
        [Property("AptixScenarioKey", "auth.scenario.password-sign-in.password-entry-sign-in-mfa-required")]
        public async Task PasswordWithTotp_Should_IssueBoundChallengeWithoutEnteringApplication()
        {
            var harness = CreateHarness();
            var user = ArrangeTotp(harness);
            const string organizationId = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
            user.Organizations.Add(EntityHeader.Create(organizationId, "Fixture"));
            user.CurrentOrganization = new LagoVista.UserAdmin.Models.Orgs.OrganizationSummary { Id = organizationId };
            var result = await harness.FlowService.LoginWithPasswordAsync(CreateRequest(user.Email));

            Assert.That(result.Successful, Is.True);
            Assert.That(result.Result.AuthenticationState, Is.EqualTo(AuthenticationResponseState.MfaRequired));
            Assert.That(result.Result.AvailableMfaProviders, Is.EqualTo(new[] { "totp" }));
            Assert.That(result.Result.MfaChallengeId, Is.EqualTo("test-challenge"));
            Assert.That(result.Result.CanEnterApplication, Is.False);
            Assert.That(user.LastLogin, Is.Null.Or.Empty);
            harness.AspNetSignInManager.Verify(x => x.SignInAsync(It.IsAny<AppUser>(), It.IsAny<bool>(), It.IsAny<string>()), Times.Never);
            harness.AppUserRepo.Verify(x => x.UpdateAsync(It.IsAny<AppUser>()), Times.Never);
            harness.Challenges.Verify(x => x.CreateAsync(It.Is<MfaChallenge>(c => c.UserId == user.Id.Value &&
                c.Email == user.Email && c.AvailableProviders.SequenceEqual(new[] { "totp" }))), Times.Once);
            RecordProof(harness);
        }

        [Test]
        public async Task TotpChallengeStoreFailure_Should_RejectWithoutStartingSession()
        {
            var harness = CreateHarness();
            var user = ArrangeTotp(harness);
            harness.Challenges.Setup(x => x.CreateAsync(It.IsAny<MfaChallenge>()))
                .ReturnsAsync(InvokeResult<MfaChallenge>.FromError("test_store_unavailable"));
            var result = await harness.FlowService.LoginWithPasswordAsync(CreateRequest(user.Email));
            Assert.That(result.Successful, Is.False);
            harness.AspNetSignInManager.Verify(x => x.SignInAsync(It.IsAny<AppUser>(), It.IsAny<bool>(), It.IsAny<string>()), Times.Never);
            harness.AppUserRepo.Verify(x => x.UpdateAsync(It.IsAny<AppUser>()), Times.Never);
        }

        [Test]
        public async Task TotpChallenge_Should_SurviveWrongCodeAndCompleteOnlyOnce()
        {
            var harness = CreateHarness();
            var user = ArrangeTotp(harness);
            var password = await harness.FlowService.LoginWithPasswordAsync(CreateRequest(user.Email));
            Assert.That(password.Successful, Is.True);
            var request = new TotpSignInRequest { Email = user.Email, MfaChallengeId = password.Result.MfaChallengeId, Totp = "000000" };
            harness.Mfa.Setup(x => x.VerifyTotpAsync(user.Id.Value, "000000", true, It.IsAny<EntityHeader>(), It.IsAny<EntityHeader>()))
                .ReturnsAsync(InvokeResult.FromError("invalid_test_code"));
            var rejected = await harness.FlowService.AuthenticateWithTotpAsync(request);
            Assert.That(rejected.Successful, Is.False);
            harness.Challenges.Verify(x => x.ConsumeAsync(It.IsAny<string>()), Times.Never);
            harness.AspNetSignInManager.Verify(x => x.SignInAsync(It.IsAny<AppUser>(), It.IsAny<bool>(), It.IsAny<string>()), Times.Never);

            request.Totp = "123456";
            harness.Mfa.Setup(x => x.VerifyTotpAsync(user.Id.Value, "123456", true, It.IsAny<EntityHeader>(), It.IsAny<EntityHeader>()))
                .ReturnsAsync(InvokeResult.Success);
            harness.AppUserRepo.Setup(x => x.UpdateAsync(user)).Returns(Task.CompletedTask);
            harness.RedirectServices.Setup(x => x.IdentityDefaultRedirectAsync(user, null)).ReturnsAsync(InvokeResult<string>.Create("/home"));
            var accepted = await harness.FlowService.AuthenticateWithTotpAsync(request);
            Assert.That(accepted.Successful, Is.True);
            Assert.That(accepted.Result.CanEnterApplication, Is.True);
            var replay = await harness.FlowService.AuthenticateWithTotpAsync(request);
            Assert.That(replay.Successful, Is.False);
            harness.Challenges.Verify(x => x.ConsumeAsync("test-challenge"), Times.Once);
            harness.AspNetSignInManager.Verify(x => x.SignInAsync(user, false, It.IsAny<string>()), Times.Once);
            harness.AppUserRepo.Verify(x => x.UpdateAsync(user), Times.Once);
        }

        private static AppUser ArrangeTotp(PasswordLoginHarness harness)
        {
            var user = ArrangeWithoutOrganization(harness, "password", SignInResult.TwoFactorRequired);
            user.TwoFactorEnabled = true;
            user.AuthenticatorKeySecretId = "test-key-reference";
            harness.AppUserRepo.Setup(x => x.FindByEmailAsync(user.Email)).ReturnsAsync(user);
            harness.AppUserRepo.Setup(x => x.FindByIdAsync(user.Id.Value)).ReturnsAsync(user);
            var config = new Mock<IAppConfig>();
            config.SetupGet(x => x.WebAddress).Returns("https://dev.nuviot.com");
            var keys = new Mock<IAppUserPasskeyCredentialRepo>(MockBehavior.Strict);
            keys.Setup(x => x.GetByUserAsync(user.Id.Value, "dev.nuviot.com")).ReturnsAsync(Array.Empty<PasskeyCredential>());
            MfaChallenge stored = null;
            harness.Challenges.Setup(x => x.CreateAsync(It.IsAny<MfaChallenge>())).ReturnsAsync((MfaChallenge c) =>
            {
                c.Id = "test-challenge";
                stored = c;
                return InvokeResult<MfaChallenge>.Create(c);
            });
            harness.Challenges.Setup(x => x.GetAsync("test-challenge")).ReturnsAsync(() =>
                stored == null ? InvokeResult<MfaChallenge>.FromError("missing") : InvokeResult<MfaChallenge>.Create(stored));
            harness.Challenges.Setup(x => x.ConsumeAsync("test-challenge")).ReturnsAsync(() =>
            {
                var consumed = stored;
                stored = null;
                return InvokeResult<MfaChallenge>.Create(consumed);
            });
            var password = new PasswordLoginFlowHandler(harness.Manager, harness.AppUserRepo.Object, keys.Object, config.Object, harness.Challenges.Object);
            var totp = new TotpAuthenticationFlowHandler(harness.AppUserRepo.Object, harness.Mfa.Object, config.Object, harness.Challenges.Object);
            harness.FlowService = new AuthenticationFlowService(password,
                new Mock<IAuthenticationFlowHandler<PasswordRecoveryRequestFlowRequest>>(MockBehavior.Strict).Object,
                totpAuthenticationHandler: totp, signInManager: harness.Manager);
            return user;
        }

        // The TRX result supplies the outcome independently. Only successful assertion paths emit this
        // safe marker, using the actual observed event order and the method's NUnit metadata.
        private static void RecordProof(PasswordLoginHarness harness)
        {
            var properties = TestContext.CurrentContext.Test.Properties;
            var observed = string.Join("|", harness.Log.Events.Select(evt => evt.Type.ToString()));
            Assert.That(observed, Is.EqualTo(properties.Get("AptixAuthEvents")));
            TestContext.Out.WriteLine("APTIX_AUTH_PROOF:" + properties.Get("AptixScenarioKey") + ";" +
                properties.Get("AptixEvidence") + ";" + observed);
        }

        private static AuthLoginRequest CreateRequest(string email, string password = "password")
        {
            return new AuthLoginRequest
            {
                Email = email,
                Password = password,
                RememberMe = true,
                LockoutOnFailure = false
            };
        }

        private static PasswordLoginHarness CreateHarness(bool useRealRedirect = false)
        {
            var log = new RecordingAuthenticationLogManager();
            var aspNetSignInManager = CreateAspNetSignInManager();
            var userManager = new Mock<IUserManager>(MockBehavior.Strict);
            var appUserRepo = new Mock<IAppUserRepo>(MockBehavior.Strict);
            var redirectServices = new Mock<IUserRedirectServices>(MockBehavior.Strict);

            IUserRedirectServices redirect = useRealRedirect
                ? new LagoVista.UserAdmin.Managers.UserRedirectServices(
                    aspNetSignInManager.Object.UserManager, new Mock<IAppConfig>().Object,
                    new Mock<IEmailSender>(MockBehavior.Strict).Object,
                    new Mock<IInviteUserRepo>(MockBehavior.Strict).Object,
                    aspNetSignInManager.Object, new Mock<IAdminLogger>().Object, log)
                : redirectServices.Object;

            var manager = new LagoVistaSignInManager(
                new Mock<IAdminLogger>().Object,
                new Mock<IDefaultRoleList>().Object,
                new Mock<IUserRoleManager>().Object,
                new Mock<IDependencyManager>().Object,
                new Mock<IOrgUserRepo>().Object,
                new Mock<IUserFavoritesManager>().Object,
                new Mock<IMostRecentlyUsedManager>().Object,
                appUserRepo.Object,
                redirect,
                log,
                new Mock<ISecurity>().Object,
                new Mock<IAppConfig>().Object,
                userManager.Object,
                new Mock<IOrganizationManager>().Object,
                new Mock<IOrganizationRepo>().Object,
                aspNetSignInManager.Object);

            var handler = new PasswordLoginFlowHandler(manager);
            var recoveryHandler = new Mock<IAuthenticationFlowHandler<PasswordRecoveryRequestFlowRequest>>(MockBehavior.Strict);

            return new PasswordLoginHarness
            {
                Manager = manager,
                Log = log,
                UserManager = userManager,
                AppUserRepo = appUserRepo,
                RedirectServices = redirectServices,
                AspNetSignInManager = aspNetSignInManager,
                FlowService = new AuthenticationFlowService(handler, recoveryHandler.Object)
            };
        }

        private static Mock<AspNetSignInManager> CreateAspNetSignInManager()
        {
            var userStore = new Mock<IUserStore<AppUser>>();
            var identityOptions = Options.Create(new IdentityOptions());
            var aspNetUserManager = new Mock<UserManager<AppUser>>(
                userStore.Object,
                identityOptions,
                new Mock<IPasswordHasher<AppUser>>().Object,
                Array.Empty<IUserValidator<AppUser>>(),
                Array.Empty<IPasswordValidator<AppUser>>(),
                new Mock<ILookupNormalizer>().Object,
                new IdentityErrorDescriber(),
                new Mock<IServiceProvider>().Object,
                new Mock<ILogger<UserManager<AppUser>>>().Object);

            return new Mock<AspNetSignInManager>(
                aspNetUserManager.Object,
                new Mock<IHttpContextAccessor>().Object,
                new Mock<IUserClaimsPrincipalFactory<AppUser>>().Object,
                identityOptions,
                new Mock<ILogger<AspNetSignInManager>>().Object,
                new Mock<IAuthenticationSchemeProvider>().Object,
                new Mock<IUserConfirmation<AppUser>>().Object);
        }

        private sealed class PasswordLoginHarness
        {
            public LagoVistaSignInManager Manager { get; set; }
            public Mock<IMfaChallengeStore> Challenges { get; } = new Mock<IMfaChallengeStore>(MockBehavior.Strict);
            public Mock<IAppUserMfaManager> Mfa { get; } = new Mock<IAppUserMfaManager>(MockBehavior.Strict);
            public RecordingAuthenticationLogManager Log { get; set; }
            public Mock<IUserManager> UserManager { get; set; }
            public Mock<IAppUserRepo> AppUserRepo { get; set; }
            public Mock<IUserRedirectServices> RedirectServices { get; set; }
            public Mock<AspNetSignInManager> AspNetSignInManager { get; set; }
            public AuthenticationFlowService FlowService { get; set; }
        }
    }
}
