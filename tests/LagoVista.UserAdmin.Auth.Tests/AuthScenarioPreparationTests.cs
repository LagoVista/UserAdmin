using System;
using System.Threading.Tasks;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Models;
using LagoVista.Core.Models.UIMetaData;
using LagoVista.Core.Validation;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.UserAdmin.Interfaces.Managers;
using LagoVista.UserAdmin.Interfaces.Repos.Security;
using LagoVista.UserAdmin.Interfaces.Repos.Testing;
using LagoVista.UserAdmin.Interfaces.Repos.Users;
using LagoVista.UserAdmin.Interfaces.REpos.Account;
using LagoVista.UserAdmin.Managers;
using LagoVista.UserAdmin.Models.Auth;
using LagoVista.UserAdmin.Models.DTOs;
using LagoVista.UserAdmin.Models.Security;
using LagoVista.UserAdmin.Models.Testing;
using LagoVista.UserAdmin.Models.Users;
using Moq;
using NUnit.Framework;

namespace LagoVista.UserAdmin.Auth.Tests
{
    [TestFixture]
    public class AuthScenarioPreparationTests
    {
        private static AppUserTestingManager CreateManager(IAppUserTestingDslRepo scenarios, IUserManager users, IUserRegistrationManager registration, IAppConfig config = null, ISecurity security = null, IAppUserRepo accounts = null, IAuthViewRepo views = null, IAuthenticationLogManager logs = null)
        {
            var logger = Mock.Of<IAdminLogger>();
            return new AppUserTestingManager(scenarios, Mock.Of<IAppUserTestRunRepo>(), Mock.Of<IDependencyManager>(),
                security ?? Mock.Of<ISecurity>(), logger, Mock.Of<IOrganizationManager>(), accounts ?? Mock.Of<IAppUserRepo>(),
                Mock.Of<IAppUserManager>(), Mock.Of<ISignInManager>(), logger, views ?? Mock.Of<IAuthViewRepo>(),
                logs ?? Mock.Of<IAuthenticationLogManager>(), users, Mock.Of<IMagicLinkManager>(), registration,
                Mock.Of<IPasswordResetCodeRepo>(), Mock.Of<IEmailVerificationCodeRepo>(), Mock.Of<ITestArtifactStorage>(),
                config ?? Mock.Of<IAppConfig>());
        }

        [TestCase("missing", "auth_lookup_login_missing")]
        [TestCase("different", "auth_lookup_login_mismatch")]
        [TestCase("matched", "auth_lookup_login_anonymous")]
        [TestCase("owner", "auth_lookup_login_org")]
        [TestCase("other", "auth_lookup_login_other")]
        [TestCase("error", "auth_lookup_login_error")]
        public async Task MissingPasswordFailureKeepsOriginalFailureAndReportsOnlySafeLookupState(string state, string expected)
        {
            var org = EntityHeader.Create(TestUserSeed.Org1.Id, "Owner");
            var actor = EntityHeader.Create("actor", "Actor");
            var config = new Mock<IAppConfig>();
            config.SetupGet(x => x.Environment).Returns(Environments.Development);
            config.SetupGet(x => x.SystemOwnerOrg).Returns(org);
            var actors = new Mock<ISystemUsers>();
            actors.SetupGet(x => x.HostUser).Returns(actor);
            var scenario = new AppUserTestScenario();
            scenario.ExpectedAuthLogEvents.Add("PasswordAuthenticationFailed");
            var scenarios = new Mock<IAppUserTestingDslRepo>();
            scenarios.Setup(x => x.GetByIdAsync("scenario")).ReturnsAsync(scenario);
            var users = new Mock<IUserManager>();
            var lookup = users.Setup(x => x.FindByNameAsync(TestUserSeed.Email));
            if (state == "error") lookup.ThrowsAsync(new InvalidOperationException("private-value"));
            else lookup.ReturnsAsync(state == "missing" ? null : new AppUser
            {
                Id = state == "different" ? "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" : TestUserSeed.User.Id,
                CurrentOrganization = state == "owner" || state == "other"
                    ? new LagoVista.UserAdmin.Models.Orgs.OrganizationSummary { Id = state == "owner" ? TestUserSeed.Org1.Id : "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB" }
                    : null
            });
            var logs = new Mock<IAuthenticationLogManager>(MockBehavior.Strict);
            var empty = ListResponse<AuthenticationLog>.Create(Array.Empty<AuthenticationLog>(), new ListRequest());
            logs.Setup(x => x.GetForUserIdAsync(TestUserSeed.User.Id, It.IsAny<ListRequest>(),
                It.Is<EntityHeader>(h => h.Id == "anonymous" || h.Id == org.Id), actor)).ReturnsAsync(empty);
            logs.Setup(x => x.GetForUserNameAsync(TestUserSeed.Email.ToLowerInvariant(), It.IsAny<ListRequest>(), org, actor)).ReturnsAsync(empty);
            var unknown = new AuthenticationLog(AuthLogTypes.PasswordAuthUserNotFound);
            logs.Setup(x => x.GetForUserNameAsync(TestUserSeed.Email.ToLowerInvariant(), It.IsAny<ListRequest>(),
                It.Is<EntityHeader>(h => h.Id == "anonymous"), actor))
                .ReturnsAsync(ListResponse<AuthenticationLog>.Create(new[] { unknown }, new ListRequest()));
            var manager = CreateManager(scenarios.Object, users.Object, Mock.Of<IUserRegistrationManager>(), config.Object, logs: logs.Object);
            var run = new AppUserTestRun { TestScenario = EntityHeader.Create("scenario", "Scenario"), Status = TestRunStatus.Passed,
                Started = DateTime.UtcNow.AddSeconds(-2).ToString("O"), Finished = DateTime.UtcNow.ToString("O") };
            var result = await manager.VerifyAdmittedForgeRunAsync(run, org, actors.Object);
            Assert.That(result.Successful, Is.False);
            Assert.That(result.Errors[0].ErrorCode, Is.EqualTo("auth_verification_password_failed_missing"));
            Assert.That(result.Errors, Has.Some.Property("ErrorCode").EqualTo("auth_lookup_user_not_found"));
            Assert.That(result.Errors, Has.Some.Property("ErrorCode").EqualTo(expected));
            foreach (var error in result.Errors) Assert.That(error.Message, Does.Not.Contain("private-value"));
            users.Verify(x => x.FindByNameAsync(TestUserSeed.Email), Times.Once());
        }

        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(true, true)]
        public async Task VerificationScopesAnonymousEventsToAdmittedFixture(bool admitted, bool stale)
        {
            var org = EntityHeader.Create("owner", "Owner");
            var actor = EntityHeader.Create("actor", "Actor");
            var config = new Mock<IAppConfig>();
            config.SetupGet(x => x.Environment).Returns(Environments.Development);
            config.SetupGet(x => x.SystemOwnerOrg).Returns(org);
            var actors = new Mock<ISystemUsers>();
            actors.SetupGet(x => x.HostUser).Returns(actor);
            var scenario = new AppUserTestScenario();
            scenario.ExpectedAuthLogEvents.Add("PasswordAuthenticationStarted");
            scenario.ExpectedAuthLogEvents.Add("PasswordAuthenticationFailed");
            var scenarios = new Mock<IAppUserTestingDslRepo>();
            scenarios.Setup(x => x.GetByIdAsync("scenario")).ReturnsAsync(scenario);
            var logs = new Mock<IAuthenticationLogManager>(MockBehavior.Strict);
            var started = new AuthenticationLog(AuthLogTypes.PasswordAuthenticationStarted) { CreationDate = DateTime.UtcNow.AddMinutes(stale ? -30 : 0) };
            var failed = new AuthenticationLog(AuthLogTypes.PasswordAuthenticationFailed);
            var empty = ListResponse<AuthenticationLog>.Create(Array.Empty<AuthenticationLog>(), new ListRequest());
            logs.Setup(x => x.GetForUserNameAsync(TestUserSeed.Email.ToLowerInvariant(), It.IsAny<ListRequest>(), org, actor)).ReturnsAsync(empty);
            logs.Setup(x => x.GetForUserIdAsync(TestUserSeed.User.Id, It.IsAny<ListRequest>(), org, actor))
                .ReturnsAsync(ListResponse<AuthenticationLog>.Create(new[] { failed }, new ListRequest()));
            if (admitted)
            {
                logs.Setup(x => x.GetForUserNameAsync(TestUserSeed.Email.ToLowerInvariant(), It.IsAny<ListRequest>(), It.Is<EntityHeader>(h => h.Id == "anonymous"), actor))
                    .ReturnsAsync(ListResponse<AuthenticationLog>.Create(new[] { started }, new ListRequest()));
                logs.Setup(x => x.GetForUserIdAsync(TestUserSeed.User.Id, It.IsAny<ListRequest>(), It.Is<EntityHeader>(h => h.Id == "anonymous"), actor)).ReturnsAsync(empty);
            }
            var manager = CreateManager(scenarios.Object, Mock.Of<IUserManager>(), Mock.Of<IUserRegistrationManager>(), config.Object, logs: logs.Object);
            var run = new AppUserTestRun { TestScenario = EntityHeader.Create("scenario", "Scenario"), Status = TestRunStatus.Passed,
                Started = DateTime.UtcNow.AddSeconds(-2).ToString("O"), Finished = DateTime.UtcNow.ToString("O") };
            var result = admitted ? await manager.VerifyAdmittedForgeRunAsync(run, org, actors.Object) : await manager.VerifyTestRunAsync(run, org, actor);
            Assert.That(result.Successful, Is.EqualTo(admitted && !stale));
            if (admitted && stale) Assert.That(result.Errors[0].ErrorCode, Is.EqualTo("auth_verification_password_started_missing"));
            logs.VerifyAll();
        }

        [TestCase(Environments.Production, "owner", "actor")]
        [TestCase(Environments.Development, "other", "actor")]
        [TestCase(Environments.Development, "owner", null)]
        public async Task ForgeRejectsInvalidAuthorityBeforeCatalogAccess(Environments environment, string organization, string actorId)
        {
            var config = new Mock<IAppConfig>();
            config.SetupGet(c => c.Environment).Returns(environment);
            config.SetupGet(c => c.SystemOwnerOrg).Returns(EntityHeader.Create("owner", "Owner"));
            var actors = new Mock<ISystemUsers>();
            if (actorId != null) actors.SetupGet(x => x.HostUser).Returns(EntityHeader.Create(actorId, "Actor"));
            var scenarios = new Mock<IAppUserTestingDslRepo>(MockBehavior.Strict);
            var manager = CreateManager(scenarios.Object, Mock.Of<IUserManager>(), Mock.Of<IUserRegistrationManager>(), config.Object);
            var result = await manager.BuildAdmittedForgePlanAsync("scenario", EntityHeader.Create(organization, "Org"), actors.Object);
            Assert.That(result.Errors[0].ErrorCode, Is.EqualTo("auth_plan_seed_authorization_failed"));
            scenarios.VerifyNoOtherCalls();
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task OnlyAdmittedForgeUsesCanonicalSeedAuditBeforePasswordWork(bool admitted)
        {
            var org = EntityHeader.Create("owner", "Owner");
            var actor = EntityHeader.Create("actor", "Actor");
            var config = new Mock<IAppConfig>();
            config.SetupGet(c => c.Environment).Returns(Environments.Development);
            config.SetupGet(c => c.SystemOwnerOrg).Returns(org);
            var actors = new Mock<ISystemUsers>();
            actors.SetupGet(x => x.HostUser).Returns(actor);
            var scenario = new AppUserTestScenario { AuthView = EntityHeader.Create("view", "View"), ActionFinder = "submit" };
            scenario.PreConditions.HasPassword = EntityHeader<SetCondition>.Create(SetCondition.Set);
            var scenarios = new Mock<IAppUserTestingDslRepo>();
            scenarios.Setup(x => x.GetByIdAsync("scenario")).ReturnsAsync(scenario);
            var views = new Mock<IAuthViewRepo>();
            views.Setup(x => x.GetByIdAsync("view")).ReturnsAsync(new AuthView { ViewId = "app.login", RouteId = "login", WebRoute = "/login" });
            var accounts = new Mock<IAppUserRepo>();
            var seed = new AppUser { Id = TestUserSeed.User.Id };
            accounts.Setup(x => x.FindByIdAsync(seed.Id)).ReturnsAsync(seed);
            var security = new Mock<ISecurity>();
            security.Setup(x => x.AuthorizeAsync(seed, AuthorizeResult.AuthorizeActions.Update, actor, org, null)).ThrowsAsync(new UnauthorizedAccessException());
            var users = new Mock<IUserManager>();
            users.Setup(x => x.GeneratePasswordResetTokenAsync(seed)).ReturnsAsync("fixture");
            users.Setup(x => x.ResetPasswordAsync(seed, "fixture", It.IsAny<string>())).ReturnsAsync(InvokeResult.FromError("fixture rejection"));
            var manager = CreateManager(scenarios.Object, users.Object, Mock.Of<IUserRegistrationManager>(), config.Object, security.Object, accounts.Object, views.Object);
            var result = admitted ? await manager.BuildAdmittedForgePlanAsync("scenario", org, actors.Object)
                : await manager.BuildRunnerPlanAsync("scenario", true, org, actor);
            Assert.That(result.Errors[0].ErrorCode, Is.EqualTo(admitted ? "auth_plan_seed_password_failed" : "auth_plan_seed_authorization_failed"));
            security.Verify(x => x.AuthorizeAsync(actor, org, typeof(AppUser), Actions.Update, seed.Id), admitted ? Times.Once() : Times.Never());
            users.Verify(x => x.GeneratePasswordResetTokenAsync(seed), admitted ? Times.Once() : Times.Never());
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task RejectionPlanProvidesEmailBeforeInvalidPasswordWithoutChangingCatalog(bool hasEmail)
        {
            const string id = "213F2A0A8D7462860F23214AD0EF8B8A";
            const string email = "[data-testid='field:email']";
            const string password = "[data-testid='field:password']";
            var org = EntityHeader.Create("owner", "Owner");
            var config = new Mock<IAppConfig>();
            config.SetupGet(c => c.Environment).Returns(Environments.Development);
            config.SetupGet(c => c.SystemOwnerOrg).Returns(org);
            var actors = new Mock<ISystemUsers>();
            actors.SetupGet(x => x.HostUser).Returns(EntityHeader.Create("actor", "Actor"));
            var scenario = new AppUserTestScenario { Id = id, Name = "Rejection", AuthView = EntityHeader.Create("view", "View"), ActionFinder = "action:sign-in" };
            scenario.PreConditions.HasPassword = EntityHeader<SetCondition>.Create(SetCondition.Set);
            if (hasEmail)
                scenario.Inputs.Add(new AppUserTestSettingsValue { Finder = email, Value = "user.email", ValueType = "string", Required = true });
            scenario.Inputs.Add(new AppUserTestSettingsValue { Finder = password, Value = "user.invalid-password", ValueType = "secret-reference" });
            var scenarios = new Mock<IAppUserTestingDslRepo>();
            scenarios.Setup(x => x.GetByIdAsync(id)).ReturnsAsync(scenario);
            var view = new AuthView { ViewId = "auth.continue.email.password", RouteId = "login", WebRoute = "/login" };
            view.Fields.Add(new AuthViewField { Finder = email, FieldType = "email-input", Required = true });
            view.Fields.Add(new AuthViewField { Finder = password, FieldType = "password-input" });
            var views = new Mock<IAuthViewRepo>();
            views.Setup(x => x.GetByIdAsync("view")).ReturnsAsync(view);
            var accounts = new Mock<IAppUserRepo>();
            var seed = new AppUser { Id = TestUserSeed.User.Id, Email = TestUserSeed.Email };
            accounts.Setup(x => x.FindByIdAsync(seed.Id)).ReturnsAsync(seed);
            var users = new Mock<IUserManager>();
            users.Setup(x => x.GeneratePasswordResetTokenAsync(seed)).ReturnsAsync("fixture");
            users.Setup(x => x.ResetPasswordAsync(seed, "fixture", It.IsAny<string>())).ReturnsAsync(InvokeResult.Success);
            var manager = CreateManager(scenarios.Object, users.Object, Mock.Of<IUserRegistrationManager>(), config.Object,
                accounts: accounts.Object, views: views.Object);
            var result = await manager.BuildAdmittedForgePlanAsync(id, org, actors.Object);
            Assert.That(result.Successful, Is.True, result.ErrorMessage);
            var plan = result.Result;
            Assert.That(plan.Inputs.Count, Is.EqualTo(2));
            Assert.That(plan.Inputs[0].Finder, Is.EqualTo(email));
            Assert.That(plan.Inputs[0].Value == TestUserSeed.Email, Is.True);
            Assert.That(plan.Inputs[1].Finder, Is.EqualTo(password));
            Assert.That(plan.Inputs[1].Value == plan.UserCredentials.InvalidPassword, Is.True);
            Assert.That(plan.Inputs[1].Value != plan.UserCredentials.Password, Is.True);
            Assert.That(scenario.Inputs.Count, Is.EqualTo(hasEmail ? 2 : 1));
        }

        [Test]
        public async Task HeadlessCatalogExceptionReturnsOnlySafeStageCode()
        {
            var scenarios = new Mock<IAppUserTestingDslRepo>();
            scenarios.Setup(repo => repo.GetByIdAsync("scenario")).ThrowsAsync(new InvalidOperationException("synthetic-sensitive-payload"));
            var manager = CreateManager(scenarios.Object, Mock.Of<IUserManager>(), Mock.Of<IUserRegistrationManager>());

            var result = await manager.BuildRunnerPlanAsync("scenario", true, EntityHeader.Create("org", "Org"), EntityHeader.Create("actor", "Actor"));

            Assert.That(result.Successful, Is.False);
            Assert.That(result.Errors[0].ErrorCode, Is.EqualTo("auth_plan_catalog_failed"));
            Assert.That(result.ErrorMessage, Does.Not.Contain("synthetic-sensitive-payload"));
            Assert.That(result.Result, Is.Null);
        }

        [Test]
        public async Task FailedPasswordResetDoesNotPublishUsableCredentials()
        {
            var user = new AppUser();
            var credentials = new TestUserCredentials();
            var users = new Mock<IUserManager>(MockBehavior.Strict);
            users.Setup(manager => manager.GeneratePasswordResetTokenAsync(user)).ReturnsAsync("synthetic-token");
            var rejected = InvokeResult.FromError("synthetic-password-reset-rejected");
            users.Setup(manager => manager.ResetPasswordAsync(user, "synthetic-token", It.IsAny<string>())).ReturnsAsync(rejected);
            var manager = CreateManager(Mock.Of<IAppUserTestingDslRepo>(), users.Object, Mock.Of<IUserRegistrationManager>());

            var result = await manager.SetTestUserCredentials(user, credentials);

            Assert.That(result, Is.SameAs(rejected));
            Assert.That(credentials.Password, Is.Null.Or.Empty);
            Assert.That(credentials.InvalidPassword, Is.Null.Or.Empty);
            users.VerifyAll();
        }

        [Test]
        public async Task SeedRegistrationDoesNotAutomaticallySignIn()
        {
            var scenario = new AppUserTestScenario();
            scenario.PreConditions.EnsureUserExists = EntityHeader<SetCondition>.Create(SetCondition.Set);
            scenario.PreConditions.UserHasEmail = EntityHeader<SetCondition>.Create(SetCondition.Set);
            var scenarios = new Mock<IAppUserTestingDslRepo>();
            scenarios.Setup(repo => repo.GetByIdAsync("scenario")).ReturnsAsync(scenario);
            var registration = new Mock<IUserRegistrationManager>(MockBehavior.Strict);
            registration.Setup(manager => manager.CreateUserAsync(It.IsAny<RegisterUser>(), false, null, It.IsAny<string>()))
                .ReturnsAsync(InvokeResult<CreateUserResponse>.FromError("synthetic-fixture-rejected"));
            var manager = CreateManager(scenarios.Object, Mock.Of<IUserManager>(), registration.Object);

            var result = await manager.ApplySetupAsync("scenario", EntityHeader.Create("org", "Org"), EntityHeader.Create("actor", "Actor"));

            Assert.That(result.Successful, Is.False);
            registration.VerifyAll();
        }
    }
}
