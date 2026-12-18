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
        private static AppUserTestingManager CreateManager(IAppUserTestingDslRepo scenarios, IUserManager users, IUserRegistrationManager registration)
        {
            var logger = Mock.Of<IAdminLogger>();
            return new AppUserTestingManager(scenarios, Mock.Of<IAppUserTestRunRepo>(), Mock.Of<IDependencyManager>(),
                Mock.Of<ISecurity>(), logger, Mock.Of<IOrganizationManager>(), Mock.Of<IAppUserRepo>(),
                Mock.Of<IAppUserManager>(), Mock.Of<ISignInManager>(), logger, Mock.Of<IAuthViewRepo>(),
                Mock.Of<IAuthenticationLogManager>(), users, Mock.Of<IMagicLinkManager>(), registration,
                Mock.Of<IPasswordResetCodeRepo>(), Mock.Of<IEmailVerificationCodeRepo>(), Mock.Of<ITestArtifactStorage>(),
                Mock.Of<IAppConfig>());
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
