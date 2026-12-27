using System.Threading.Tasks;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Models;
using LagoVista.Core.Validation;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.UserAdmin.Interfaces;
using LagoVista.UserAdmin.Interfaces.Managers;
using LagoVista.UserAdmin.Interfaces.Repos.Orgs;
using LagoVista.UserAdmin.Interfaces.Repos.Security;
using LagoVista.UserAdmin.Interfaces.Repos.Users;
using LagoVista.UserAdmin.Managers;
using LagoVista.UserAdmin.Models.Users;
using Moq;
using NUnit.Framework;

namespace LagoVista.UserAdmin.Auth.Tests
{
    [TestFixture]
    public class UserProfileUpdateTests
    {
        private static readonly EntityHeader Org = EntityHeader.Create("DDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDD", "Organization");
        private static readonly EntityHeader User = EntityHeader.Create("CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC", "User");

        private static AppUserManager Manager(Mock<IAppUserRepo> repo, Mock<IUserRedirectServices> redirect, Mock<ISignInManager> signIn)
        {
            var logger = Mock.Of<IAdminLogger>();
            return new AppUserManager(repo.Object, Mock.Of<IUserRoleRepo>(), Mock.Of<IDependencyManager>(),
                Mock.Of<ISecurity>(), logger, Mock.Of<IOrganizationManager>(), Mock.Of<IOrgUserRepo>(),
                Mock.Of<IAppConfig>(), Mock.Of<IUserVerficationManager>(), Mock.Of<IOrganizationRepo>(),
                Mock.Of<IAuthTokenManager>(), Mock.Of<ISubscriptionManager>(), Mock.Of<IUserManager>(),
                Mock.Of<ISecureStorage>(), Mock.Of<IBackgroundServiceTaskQueue>(), redirect.Object,
                Mock.Of<IAuthenticationLogManager>(), signIn.Object, logger);
        }

        private static AppUser Account() => new AppUser
        {
            Id = User.Id, FirstName = "Old", LastName = "Name", Email = "test@example.invalid",
            EmailConfirmed = true, PhoneNumber = "5550100", PasswordHash = "synthetic-hash"
        };

        [Test]
        public async Task ProfileUpdate_PersistsNamesAndRefreshesWithoutRegistrationRedirect()
        {
            var account = Account();
            var repo = new Mock<IAppUserRepo>(MockBehavior.Strict);
            repo.Setup(x => x.FindByIdAsync(User.Id)).ReturnsAsync(account);
            repo.Setup(x => x.UpdateAsync(account)).Returns(Task.CompletedTask);
            var redirect = new Mock<IUserRedirectServices>(MockBehavior.Strict);
            var signIn = new Mock<ISignInManager>(MockBehavior.Strict);
            signIn.Setup(x => x.RefreshUserLoginAsync(account)).Returns(Task.CompletedTask);

            var result = await Manager(repo, redirect, signIn).UpdateProfileAsync(
                new UserProfileUpdate { FirstName = " New ", LastName = " Person " }, Org, User);

            Assert.That(result.Successful, Is.True);
            Assert.That(result.RedirectURL, Is.Null.Or.Empty);
            Assert.That(account.FirstName, Is.EqualTo("New"));
            Assert.That(account.LastName, Is.EqualTo("Person"));
            Assert.That(account.Email, Is.EqualTo("TEST@EXAMPLE.INVALID"));
            Assert.That(account.EmailConfirmed, Is.True);
            Assert.That(account.PhoneNumber, Is.EqualTo("5550100"));
            Assert.That(account.PasswordHash, Is.EqualTo("synthetic-hash"));
            repo.Verify(x => x.FindByIdAsync(User.Id), Times.Once);
            repo.Verify(x => x.UpdateAsync(account), Times.Once);
            signIn.Verify(x => x.RefreshUserLoginAsync(account), Times.Once);
            redirect.VerifyNoOtherCalls();
        }

        [Test]
        public async Task InvalidNames_DoNotSaveRefreshOrRedirect()
        {
            var repo = new Mock<IAppUserRepo>(MockBehavior.Strict);
            var redirect = new Mock<IUserRedirectServices>(MockBehavior.Strict);
            var signIn = new Mock<ISignInManager>(MockBehavior.Strict);

            var result = await Manager(repo, redirect, signIn).UpdateProfileAsync(
                new UserProfileUpdate { FirstName = " ", LastName = "Person" }, Org, User);

            Assert.That(result.Successful, Is.False);
            Assert.That(result.RedirectURL, Is.Null.Or.Empty);
            repo.VerifyNoOtherCalls();
            signIn.VerifyNoOtherCalls();
            redirect.VerifyNoOtherCalls();
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task RegistrationAndLegacyEntryPoint_RetainRedirect(bool legacy)
        {
            var account = Account();
            var repo = new Mock<IAppUserRepo>(MockBehavior.Strict);
            repo.Setup(x => x.FindByIdAsync(User.Id)).ReturnsAsync(account);
            repo.Setup(x => x.UpdateAsync(account)).Returns(Task.CompletedTask);
            var redirect = new Mock<IUserRedirectServices>(MockBehavior.Strict);
            redirect.Setup(x => x.IdentityDefaultRedirectAsync(account, null))
                .ReturnsAsync(InvokeResult<string>.Create("/next-registration-step"));
            var signIn = new Mock<ISignInManager>(MockBehavior.Strict);
            signIn.Setup(x => x.RefreshUserLoginAsync(account)).Returns(Task.CompletedTask);
            var manager = Manager(repo, redirect, signIn);
            var input = new BasicUserInfo { FirstName = "New", LastName = "Person" };

            var result = legacy
                ? await manager.UpdateBasicInformationAsync(input, Org, User)
                : await manager.CompleteRegistrationProfileAsync(input, Org, User);

            Assert.That(result.Successful, Is.True);
            Assert.That(result.RedirectURL, Is.EqualTo("/next-registration-step"));
            redirect.Verify(x => x.IdentityDefaultRedirectAsync(account, null), Times.Once);
            repo.Verify(x => x.UpdateAsync(account), Times.Once);
            signIn.Verify(x => x.RefreshUserLoginAsync(account), Times.Once);
        }
    }
}
