using LagoVista.Core.Interfaces;
using LagoVista.Core.Managers;
using LagoVista.Core.PlatformSupport;
using LagoVista.UserAdmin.Interfaces;
using LagoVista.UserAdmin.Interfaces.Managers;
using LagoVista.UserAdmin.Interfaces.Repos.Orgs;
using LagoVista.UserAdmin.Interfaces.Repos.Security;
using LagoVista.UserAdmin.Interfaces.Repos.Users;
using LagoVista.UserAdmin.Managers;
using LagoVista.UserAdmin.Models.Orgs;
using LagoVista.UserAdmin.Models.Users;
using Moq;
using NUnit.Framework;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace LagoVista.UserAdmin.Auth.Tests
{
    [TestFixture]
    public class ExternalIntelligenceCredentialSettingsTests
    {
        private const string OrgId = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";
        private const string UserId = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        private const string TestCredential = "test-only-not-a-real-api-credential-0001";
        private readonly LagoVista.Core.Models.EntityHeader _org = LagoVista.Core.Models.EntityHeader.Create(OrgId, "Test Org");
        private readonly LagoVista.Core.Models.EntityHeader _user = LagoVista.Core.Models.EntityHeader.Create(UserId, "Test Admin");
        private Mock<IOrganizationRepo> _repo;
        private Mock<IOrgUserRepo> _members;
        private Mock<ISecureStorage> _storage;
        private Organization _record;
        private OrgManager _manager;

        [SetUp]
        public void Setup()
        {
            _record = new Organization { Id = OrgId, Namespace = "testnamespace", Name = "Test Org", ExternalIntelligenceMcpCredentialSecretId = "previous-test-reference" };
            _repo = new Mock<IOrganizationRepo>(MockBehavior.Strict);
            _members = new Mock<IOrgUserRepo>(MockBehavior.Strict);
            _storage = new Mock<ISecureStorage>(MockBehavior.Strict);
            _repo.Setup(x => x.GetOrganizationAsync(OrgId)).ReturnsAsync(_record);
            var services = new Mock<ICoreAppServices>();
            services.SetupGet(x => x.Logger).Returns(Mock.Of<ILogger>());
            services.SetupGet(x => x.AppConfig).Returns(Mock.Of<IAppConfig>());
            services.SetupGet(x => x.DependencyManager).Returns(Mock.Of<IDependencyManager>());
            services.SetupGet(x => x.Security).Returns(Mock.Of<ISecurity>());
            services.SetupGet(x => x.Clock).Returns(Mock.Of<IClock>());
            _manager = new OrgManager(_repo.Object, Mock.Of<IOrgLocationRepo>(), _members.Object,
                Mock.Of<IAppUserRepo>(), Mock.Of<IInviteUserRepo>(), Mock.Of<ILocationUserRepo>(),
                Mock.Of<ILocationRoleRepo>(), Mock.Of<IEmailSender>(), Mock.Of<IOrgInitializer>(), new DefaultRoleList(),
                Mock.Of<IOwnedObjectRepo>(), Mock.Of<IUserRoleRepo>(), Mock.Of<IUserRoleManager>(),
                Mock.Of<IAuthenticationLogManager>(), Mock.Of<ISubscriptionManager>(), Mock.Of<ILocationDiagramRepo>(),
                Mock.Of<IRoleRepo>(), _storage.Object, services.Object, Mock.Of<IOrgInformationSource>());
        }

        [Test]
        public void NonAdminCannotReadOrChangeSettings()
        {
            _members.Setup(x => x.IsUserOrgAdminAsync(OrgId, UserId)).ReturnsAsync(false);
            Assert.ThrowsAsync<System.UnauthorizedAccessException>(async () => await _manager.GetExternalIntelligenceCredentialSettingsAsync(_org, _user));
            Assert.ThrowsAsync<System.UnauthorizedAccessException>(async () => await _manager.SetExternalIntelligenceCredentialAsync(TestCredential, _org, _user));
            Assert.ThrowsAsync<System.UnauthorizedAccessException>(async () => await _manager.RevokeExternalIntelligenceCredentialAsync(_org, _user));
            _repo.Verify(x => x.GetOrganizationAsync(It.IsAny<string>()), Times.Never);
            _storage.VerifyNoOtherCalls();
        }

        [Test]
        public async Task StatusReturnsNamespaceAndConfiguredFlagWithoutReadingSecret()
        {
            _members.Setup(x => x.IsUserOrgAdminAsync(OrgId, UserId)).ReturnsAsync(true);
            var result = await _manager.GetExternalIntelligenceCredentialSettingsAsync(_org, _user);
            Assert.That(result.Successful, Is.True);
            Assert.That(result.Result.Namespace, Is.EqualTo("testnamespace"));
            Assert.That(result.Result.CredentialConfigured, Is.True);
            Assert.That(Newtonsoft.Json.JsonConvert.SerializeObject(result.Result), Does.Not.Contain("previous-test-reference"));
            _storage.VerifyNoOtherCalls();
        }

        [Test]
        public async Task ReplacementStoresNewSecretBeforePersistingReferenceAndRemovingPrevious()
        {
            _members.Setup(x => x.IsUserOrgAdminAsync(OrgId, UserId)).ReturnsAsync(true);
            var sequence = new MockSequence();
            _storage.InSequence(sequence).Setup(x => x.AddSecretAsync(It.Is<LagoVista.Core.Models.EntityHeader>(h => h.Id == OrgId), TestCredential))
                .ReturnsAsync(LagoVista.Core.Validation.InvokeResult<string>.Create("new-test-reference"));
            _repo.InSequence(sequence).Setup(x => x.UpdateOrganizationAsync(It.Is<Organization>(o => o.ExternalIntelligenceMcpCredentialSecretId == "new-test-reference")))
                .Returns(Task.CompletedTask);
            _storage.InSequence(sequence).Setup(x => x.RemoveSecretAsync(It.Is<LagoVista.Core.Models.EntityHeader>(h => h.Id == OrgId), "previous-test-reference"))
                .ReturnsAsync(LagoVista.Core.Validation.InvokeResult.Success);
            var result = await _manager.SetExternalIntelligenceCredentialAsync(TestCredential, _org, _user);
            Assert.That(result.Successful, Is.True);
            Assert.That(result.Result.CredentialConfigured, Is.True);
            Assert.That(_record.ExternalIntelligenceMcpCredentialSecretId, Is.EqualTo("new-test-reference"));
        }

        [Test]
        public async Task FailedSecretCreationLeavesPreviousReferenceAndSecretUntouched()
        {
            _members.Setup(x => x.IsUserOrgAdminAsync(OrgId, UserId)).ReturnsAsync(true);
            _storage.Setup(x => x.AddSecretAsync(It.IsAny<LagoVista.Core.Models.EntityHeader>(), TestCredential))
                .ReturnsAsync(LagoVista.Core.Validation.InvokeResult<string>.FromError("test storage failure"));
            var result = await _manager.SetExternalIntelligenceCredentialAsync(TestCredential, _org, _user);
            Assert.That(result.Successful, Is.False);
            Assert.That(_record.ExternalIntelligenceMcpCredentialSecretId, Is.EqualTo("previous-test-reference"));
            _repo.Verify(x => x.UpdateOrganizationAsync(It.IsAny<Organization>()), Times.Never);
            _storage.Verify(x => x.RemoveSecretAsync(It.IsAny<LagoVista.Core.Models.EntityHeader>(), It.IsAny<string>()), Times.Never);
        }

        [Test]
        public async Task RevokeClearsPersistedReferenceBeforeRemovingSecret()
        {
            _members.Setup(x => x.IsUserOrgAdminAsync(OrgId, UserId)).ReturnsAsync(true);
            var sequence = new MockSequence();
            _repo.InSequence(sequence).Setup(x => x.UpdateOrganizationAsync(It.Is<Organization>(o => o.ExternalIntelligenceMcpCredentialSecretId == null)))
                .Returns(Task.CompletedTask);
            _storage.InSequence(sequence).Setup(x => x.RemoveSecretAsync(It.Is<LagoVista.Core.Models.EntityHeader>(h => h.Id == OrgId), "previous-test-reference"))
                .ReturnsAsync(LagoVista.Core.Validation.InvokeResult.Success);
            var result = await _manager.RevokeExternalIntelligenceCredentialAsync(_org, _user);
            Assert.That(result.Successful, Is.True);
            Assert.That(result.Result.CredentialConfigured, Is.False);
        }

        [Test]
        public async Task InvalidCredentialNeverTouchesSecureStorage()
        {
            _members.Setup(x => x.IsUserOrgAdminAsync(OrgId, UserId)).ReturnsAsync(true);
            var result = await _manager.SetExternalIntelligenceCredentialAsync("short", _org, _user);
            Assert.That(result.Successful, Is.False);
            _storage.VerifyNoOtherCalls();
            _repo.Verify(x => x.UpdateOrganizationAsync(It.IsAny<Organization>()), Times.Never);
        }
    }

    [TestFixture]
    public class ProvisionalOrganizationBootstrapTests
    {
        [Test]
        public async Task CreateProvisionalOrganizationAsync_Should_Bootstrap_First_User_Without_Rereading_Organization()
        {
            const string appUserId = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
            const string organizationId = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";

            var organizationRepo = new Mock<IOrganizationRepo>();
            var orgUserRepo = new Mock<IOrgUserRepo>();
            var appUserRepo = new Mock<IAppUserRepo>();
            var userRoleManager = new Mock<IUserRoleManager>();
            var coreAppServices = new Mock<ICoreAppServices>();

            organizationRepo
                .Setup(repo => repo.QueryOrganizationExistAsync(organizationId))
                .ReturnsAsync(false);
            organizationRepo
                .Setup(repo => repo.AddOrganizationAsync(It.IsAny<Organization>()))
                .Returns(Task.CompletedTask);
            orgUserRepo
                .Setup(repo => repo.QueryOrgHasUserAsync(organizationId, appUserId))
                .ReturnsAsync(false);
            orgUserRepo
                .Setup(repo => repo.AddOrgUserAsync(It.IsAny<OrgUser>()))
                .Returns(Task.CompletedTask);
            appUserRepo
                .Setup(repo => repo.UpdateAsync(It.IsAny<AppUser>()))
                .Returns(Task.CompletedTask);
            userRoleManager
                .Setup(manager => manager.UserHasRoleAsync(It.IsAny<string>(), appUserId, organizationId))
                .ReturnsAsync(true);
            coreAppServices
                .SetupGet(services => services.Logger)
                .Returns(Mock.Of<ILogger>());

            coreAppServices
                .SetupGet(services => services.AppConfig)
                .Returns(Mock.Of<IAppConfig>());

            coreAppServices
                .SetupGet(services => services.DependencyManager)
                .Returns(Mock.Of<IDependencyManager>());

            coreAppServices
                .SetupGet(services => services.Security)
                .Returns(Mock.Of<ISecurity>());

            coreAppServices
                .SetupGet(services => services.Clock)
                .Returns(Mock.Of<IClock>());


            var manager = new OrgManager(
                organizationRepo.Object,
                Mock.Of<IOrgLocationRepo>(),
                orgUserRepo.Object,
                appUserRepo.Object,
                Mock.Of<IInviteUserRepo>(),
                Mock.Of<ILocationUserRepo>(),
                Mock.Of<ILocationRoleRepo>(),
                Mock.Of<IEmailSender>(),
                Mock.Of<IOrgInitializer>(),
                new DefaultRoleList(),
                Mock.Of<IOwnedObjectRepo>(),
                Mock.Of<IUserRoleRepo>(),
                userRoleManager.Object,
                Mock.Of<IAuthenticationLogManager>(),
                Mock.Of<ISubscriptionManager>(),
                Mock.Of<ILocationDiagramRepo>(),
                Mock.Of<IRoleRepo>(),
                Mock.Of<ISecureStorage>(),
                coreAppServices.Object,
                Mock.Of<IOrgInformationSource>());

            var appUser = new AppUser(null, "provisional-user", "Provisional Environment")
            {
                Id = appUserId,
                IsAnonymous = true,
                Organizations = new List<LagoVista.Core.Models.EntityHeader>()
            };

            var result = await manager.CreateProvisionalOrganizationAsync(appUser, organizationId);

            Assert.That(result.Successful, Is.True);
            Assert.That(result.Result.Id.ToString(), Is.EqualTo(organizationId));
            Assert.That(result.Result.Namespace.Value, Is.EqualTo($"provisional{organizationId.ToLowerInvariant()}"));
            Assert.That(result.Result.DefaultVectorCollectionName, Is.EqualTo($"{result.Result.Namespace}-indexes"));
            Assert.That(appUser.CurrentOrganization.Id.ToString(), Is.EqualTo(organizationId));
            Assert.That(appUser.Organizations, Has.Count.EqualTo(1));
            Assert.That(appUser.Organizations[0].Id.ToString(), Is.EqualTo(organizationId));

            organizationRepo.Verify(repo => repo.AddOrganizationAsync(It.Is<Organization>(org => org.Id.ToString() == organizationId)), Times.Once);
            organizationRepo.Verify(repo => repo.GetOrganizationAsync(It.IsAny<string>()), Times.Never);
            orgUserRepo.Verify(repo => repo.AddOrgUserAsync(It.Is<OrgUser>(orgUser =>
                orgUser.OrgId.ToString() == organizationId &&
                orgUser.UserId.ToString() == appUserId &&
                orgUser.IsOrgAdmin &&
                orgUser.IsAppBuilder)), Times.Once);
        }
    }
}
