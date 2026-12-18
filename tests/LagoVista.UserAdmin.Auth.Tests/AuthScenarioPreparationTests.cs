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
        private static AppUserTestingManager CreateManager(IAppUserTestingDslRepo scenarios, IUserManager users, IUserRegistrationManager registration, IAppConfig config = null, ISecurity security = null, IAppUserRepo accounts = null, IAuthViewRepo views = null)
        {
            var logger = Mock.Of<IAdminLogger>();
            return new AppUserTestingManager(scenarios, Mock.Of<IAppUserTestRunRepo>(), Mock.Of<IDependencyManager>(),
                security ?? Mock.Of<ISecurity>(), logger, Mock.Of<IOrganizationManager>(), accounts ?? Mock.Of<IAppUserRepo>(),
                Mock.Of<IAppUserManager>(), Mock.Of<ISignInManager>(), logger, views ?? Mock.Of<IAuthViewRepo>(),
                Mock.Of<IAuthenticationLogManager>(), users, Mock.Of<IMagicLinkManager>(), registration,
                Mock.Of<IPasswordResetCodeRepo>(), Mock.Of<IEmailVerificationCodeRepo>(), Mock.Of<ITestArtifactStorage>(),
                config ?? Mock.Of<IAppConfig>());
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
