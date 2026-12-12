using LagoVista.Core.Interfaces;
using LagoVista.Core.Managers;
using LagoVista.Core.Models;
using LagoVista.Core.PlatformSupport;
using LagoVista.Core.Validation;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.UserAdmin.Interfaces;
using LagoVista.UserAdmin.Interfaces.Managers;
using LagoVista.UserAdmin.Interfaces.Repos.Orgs;
using LagoVista.UserAdmin.Interfaces.Repos.Security;
using LagoVista.UserAdmin.Interfaces.Repos.Users;
using LagoVista.UserAdmin.Managers;
using LagoVista.UserAdmin.Models.DTOs;
using LagoVista.UserAdmin.Models.Orgs;
using LagoVista.UserAdmin.Models.Users;
using Moq;
using NUnit.Framework;
using System.Threading.Tasks;

namespace LagoVista.UserAdmin.Auth.Tests
{
    [TestFixture]
    public sealed class OrganizationAdministrationSecurityTests
    {
        private const string OrgId = "11111111111111111111111111111111";
        private const string ActorId = "22222222222222222222222222222222";
        private const string TargetId = "33333333333333333333333333333333";
        private const string ForeignId = "44444444444444444444444444444444";
        private const string InviteId = "55555555555555555555555555555555";
        private static EntityHeader Org => EntityHeader.Create(OrgId, "Test org");
        private static EntityHeader Actor => EntityHeader.Create(ActorId, "Test actor");

        private sealed class Fixture
        {
            internal readonly Mock<IOrgUserRepo> Memberships = new();
            internal readonly Mock<IUserManager> Users = new();
            internal readonly Mock<IAppUserRepo> Repo = new();
            internal readonly Mock<IInviteUserRepo> Invites = new();
            internal readonly Mock<IOrganizationRepo> OrganizationRepo = new();
            internal readonly Mock<IOrganizationManager> OrganizationManager = new();
            internal readonly Mock<IEmailSender> Email = new();
            internal readonly Mock<ISecurity> Security = new();
            internal readonly AppUser Admin = new AppUser("admin@example.invalid", "admin", "Admin") { Id = ActorId, IsOrgAdmin = true };
            internal readonly AppUser Target = new AppUser("target@example.invalid", "target", "Target") { Id = TargetId };
            internal readonly RecordingAuthenticationLogManager Log = new();
            internal Fixture(string scenario)
            {
                Admin.IsAccountDisabled = scenario == "disabled";
                Admin.IsAnonymous = scenario == "anonymous";
                Admin.IsUserDevice = scenario == "device";
                Target.IsSystemAdmin = scenario == "system-target";
                Users.Setup(x => x.FindByIdAsync(ActorId)).ReturnsAsync(Admin);
                Users.Setup(x => x.FindByIdAsync(TargetId)).ReturnsAsync(Target);
                Repo.Setup(x => x.FindByIdAsync(ActorId)).ReturnsAsync(Admin);
                Repo.Setup(x => x.FindByIdAsync(TargetId)).ReturnsAsync(Target);
                Memberships.Setup(x => x.GetOrgUserAsync(OrgId, ActorId)).ReturnsAsync(
                    scenario == "removed" ? null : new OrgUser(scenario == "foreign-actor" ? ForeignId : OrgId, ActorId)
                    { IsOrgAdmin = scenario != "ordinary" });
                Memberships.Setup(x => x.GetOrgUserAsync(OrgId, TargetId)).ReturnsAsync(
                    scenario == "foreign-target" ? null : new OrgUser(OrgId, TargetId));
                // Model legacy permissive security; real membership must still control the operation.
                Security.Setup(x => x.UserHasCoreRole(It.IsAny<ManagerBase.CoreSecurityRoles>())).Returns(true);
            }

            internal PasswordManager Passwords() => new PasswordManager(Mock.Of<IAuthRequestValidators>(),
                Users.Object, Email.Object, Mock.Of<IPasswordResetCodeRepo>(), Mock.Of<IDependencyManager>(),
                Security.Object, Log, Mock.Of<IAdminLogger>(), Mock.Of<IAppConfig>(), Memberships.Object);

            internal OrgManager Organizations()
            {
                var core = new Mock<ICoreAppServices>();
                var appConfig = new Mock<IAppConfig>();
                appConfig.SetupGet(x => x.AppName).Returns("NuvIoT");
                appConfig.SetupGet(x => x.WebAddress).Returns("https://example.invalid");
                core.SetupGet(x => x.Logger).Returns(Mock.Of<ILogger>());
                core.SetupGet(x => x.AppConfig).Returns(appConfig.Object);
                core.SetupGet(x => x.DependencyManager).Returns(Mock.Of<IDependencyManager>());
                core.SetupGet(x => x.Security).Returns(Security.Object);
                core.SetupGet(x => x.Clock).Returns(Mock.Of<IClock>());
                return new OrgManager(OrganizationRepo.Object, Mock.Of<IOrgLocationRepo>(),
                    Memberships.Object, Repo.Object, Invites.Object, Mock.Of<ILocationUserRepo>(),
                    Mock.Of<ILocationRoleRepo>(), Email.Object, Mock.Of<IOrgInitializer>(), new DefaultRoleList(),
                    Mock.Of<IOwnedObjectRepo>(), Mock.Of<IUserRoleRepo>(), Mock.Of<IUserRoleManager>(),
                    Log, Mock.Of<ISubscriptionManager>(), Mock.Of<ILocationDiagramRepo>(), Mock.Of<IRoleRepo>(),
                    Mock.Of<ISecureStorage>(), core.Object, Mock.Of<IOrgInformationSource>());
            }

            internal AppUserManager Accounts() => new AppUserManager(Repo.Object, Mock.Of<IUserRoleRepo>(),
                Mock.Of<IDependencyManager>(), Security.Object, Mock.Of<IAdminLogger>(), OrganizationManager.Object,
                Memberships.Object, Mock.Of<IAppConfig>(), Mock.Of<IUserVerficationManager>(),
                Mock.Of<IOrganizationRepo>(), Mock.Of<IAuthTokenManager>(), Mock.Of<ISubscriptionManager>(),
                Users.Object, Mock.Of<ISecureStorage>(), Mock.Of<IBackgroundServiceTaskQueue>(),
                Mock.Of<IUserRedirectServices>(), Log, Mock.Of<ISignInManager>(), Mock.Of<IAdminLogger>());
        }

        [TestCase("ordinary")]
        [TestCase("removed")]
        [TestCase("foreign-actor")]
        [TestCase("disabled")]
        [TestCase("anonymous")]
        [TestCase("device")]
        [TestCase("foreign-target")]
        [TestCase("system-target")]
        public async Task PasswordResetDenialPrecedesCredentialMutation(string scenario)
        {
            var f = new Fixture(scenario);
            var result = await f.Passwords().SetUserPasswordAsync(new ChangePassword { UserId = TargetId, NewPassword = "Synthetic-Test-Password!" }, Org, Actor);
            Assert.That(result.Successful, Is.False);
            f.Users.Verify(x => x.GeneratePasswordResetTokenAsync(It.IsAny<AppUser>()), Times.Never);
            f.Users.Verify(x => x.ResetPasswordAsync(It.IsAny<AppUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Test]
        public async Task LiveSameOrganizationAdministratorCanResetPassword()
        {
            var f = new Fixture("allowed");
            f.Admin.IsOrgAdmin = false; // cached flag is not authority
            f.Users.Setup(x => x.GeneratePasswordResetTokenAsync(f.Target)).ReturnsAsync("synthetic-reset-token");
            f.Users.Setup(x => x.ResetPasswordAsync(f.Target, "synthetic-reset-token", "Synthetic-Test-Password!")).ReturnsAsync(InvokeResult.Success);
            var result = await f.Passwords().SetUserPasswordAsync(new ChangePassword { UserId = TargetId, NewPassword = "Synthetic-Test-Password!" }, Org, Actor);
            Assert.That(result.Successful, Is.True);
            f.Users.Verify(x => x.ResetPasswordAsync(f.Target, "synthetic-reset-token", "Synthetic-Test-Password!"), Times.Once);
        }

        [TestCase("ordinary")]
        [TestCase("removed")]
        [TestCase("disabled")]
        [TestCase("anonymous")]
        [TestCase("device")]
        public async Task InvitationOperationsDenyBeforeRepositoryOrEmailActivity(string scenario)
        {
            var f = new Fixture(scenario);
            var manager = f.Organizations();
            Assert.That((await manager.InviteUserAsync(new InviteUser { Name = "Test", Email = "invite@example.invalid" }, Org, Actor)).Successful, Is.False);
            Assert.That((await manager.RevokeInvitationAsync(InviteId, Org, Actor)).Successful, Is.False);
            Assert.That((await manager.ResendInvitationAsync(InviteId, Org, Actor)).Successful, Is.False);
            Assert.That(f.Invites.Invocations, Is.Empty);
            Assert.That(f.Email.Invocations, Is.Empty);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task RevocationRequiresPersistedInvitationOwnership(bool sameOrg)
        {
            var f = new Fixture("allowed");
            var invite = new Invitation { RowKey = InviteId, PartitionKey = sameOrg ? OrgId : ForeignId,
                OrganizationId = sameOrg ? OrgId : ForeignId, Status = Invitation.StatusTypes.Sent };
            f.Invites.Setup(x => x.GetInvitationAsync(InviteId)).ReturnsAsync(invite);
            var result = await f.Organizations().RevokeInvitationAsync(InviteId, Org, Actor);
            Assert.That(result.Successful, Is.EqualTo(sameOrg));
            f.Invites.Verify(x => x.UpdateInvitationAsync(invite), sameOrg ? Times.Once() : Times.Never());
            Assert.That(invite.Status, Is.EqualTo(sameOrg ? Invitation.StatusTypes.Revoked : Invitation.StatusTypes.Sent));
        }

        [TestCase("ordinary")]
        [TestCase("removed")]
        [TestCase("disabled")]
        [TestCase("anonymous")]
        [TestCase("device")]
        [TestCase("foreign-target")]
        [TestCase("system-target")]
        public async Task AccountDisablingDenialPrecedesAccountMutation(string scenario)
        {
            var f = new Fixture(scenario);
            var result = await f.Accounts().DisableAccountAsync(TargetId, Org, Actor);
            Assert.That(result.Successful, Is.False);
            Assert.That(f.Target.IsAccountDisabled, Is.False);
            f.Repo.Verify(x => x.UpdateAsync(It.IsAny<AppUser>()), Times.Never);
        }

        [Test]
        public async Task LiveSameOrganizationAdminCanDisableAccount()
        {
            var f = new Fixture("allowed");
            var result = await f.Accounts().DisableAccountAsync(TargetId, Org, Actor);
            Assert.That(result.Successful, Is.True);
            Assert.That(f.Target.IsAccountDisabled, Is.True);
            f.Repo.Verify(x => x.UpdateAsync(f.Target), Times.Once);
        }

        [TestCase("ordinary")]
        [TestCase("removed")]
        [TestCase("disabled")]
        [TestCase("anonymous")]
        [TestCase("device")]
        [TestCase("foreign-target")]
        [TestCase("system-target")]
        public async Task ApprovalDenialPrecedesTargetMutation(string scenario)
        {
            var f = new Fixture(scenario);
            var result = await f.Accounts().SetApprovedAsync(TargetId, Org, Actor);
            Assert.That(result.Successful, Is.False);
            f.Repo.Verify(x => x.UpdateAsync(It.IsAny<AppUser>()), Times.Never);
        }

        [Test]
        public async Task ApprovalActivatesPendingSameOrganizationAccountAfterMembershipAuthorization()
        {
            var f = new Fixture("allowed");
            f.Target.IsAccountDisabled = true;
            f.OrganizationManager.Setup(x => x.GetOrganizationAsync(OrgId, Org, Actor))
                .ReturnsAsync(new Organization { Id = OrgId, Name = "Test organization", Namespace = "testorg" });
            f.Repo.Setup(x => x.UpdateAsync(f.Target)).Returns(Task.CompletedTask);

            var result = await f.Accounts().SetApprovedAsync(TargetId, Org, Actor);

            Assert.That(result.Successful, Is.True);
            Assert.That(f.Target.EmailConfirmed, Is.True);
            Assert.That(f.Target.PhoneNumberConfirmed, Is.True);
            Assert.That(f.Target.IsAccountDisabled, Is.False);
            f.Repo.Verify(x => x.UpdateAsync(f.Target), Times.Once);
        }

        [Test]
        public async Task InvitationCreationReplacesExistingInvitationOnlyAfterAuthorizationAndSendsNewInvitation()
        {
            var f = new Fixture("allowed");
            var organization = new Organization { Id = OrgId, Name = "Test organization", Namespace = "testorg" };
            var oldInvite = new Invitation
            {
                RowKey = InviteId, PartitionKey = OrgId, OrganizationId = OrgId,
                Status = Invitation.StatusTypes.Sent
            };
            Invitation created = null;
            f.OrganizationRepo.Setup(x => x.GetOrganizationAsync(OrgId)).ReturnsAsync(organization);
            f.Repo.Setup(x => x.FindByIdAsync(ActorId)).ReturnsAsync(f.Admin);
            f.Memberships.Setup(x => x.QueryOrgHasUserByEmailAsync(OrgId, "invite@example.invalid")).ReturnsAsync(false);
            f.Invites.Setup(x => x.GetInviteByOrgIdAndEmailAsync(OrgId, "invite@example.invalid")).ReturnsAsync(oldInvite);
            f.Invites.Setup(x => x.InsertInvitationAsync(It.IsAny<Invitation>()))
                .Callback<Invitation>(invite => created = invite).Returns(Task.CompletedTask);
            f.Invites.Setup(x => x.GetInvitationAsync(It.IsAny<string>())).ReturnsAsync(() => created);
            f.Invites.Setup(x => x.UpdateInvitationAsync(It.IsAny<Invitation>())).Returns(Task.CompletedTask);
            f.Email.Setup(x => x.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                    Org, Actor, It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync(InvokeResult.Success);

            var result = await f.Organizations().InviteUserAsync(
                new InviteUser { Name = "Invited User", Email = "invite@example.invalid", Message = "Welcome" }, Org, Actor);

            Assert.That(result.Successful, Is.True, result.ErrorMessage);
            Assert.That(oldInvite.Status, Is.EqualTo(Invitation.StatusTypes.Replaced));
            Assert.That(created, Is.Not.Null);
            Assert.That(created.OrganizationId, Is.EqualTo(OrgId));
            Assert.That(created.PartitionKey, Is.EqualTo(OrgId));
            Assert.That(created.Status, Is.EqualTo(Invitation.StatusTypes.Sent));
            f.Invites.Verify(x => x.InsertInvitationAsync(It.IsAny<Invitation>()), Times.Once);
            f.Email.Verify(x => x.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                Org, Actor, It.IsAny<string>(), It.IsAny<string>()), Times.Once);
        }

        [Test]
        public async Task InvitationResendRequiresSameOrganizationAndUpdatesStatusAfterSuccessfulDelivery()
        {
            var f = new Fixture("allowed");
            var invite = new Invitation { RowKey = InviteId, PartitionKey = OrgId, OrganizationId = OrgId, Email = "invite@example.invalid", Status = Invitation.StatusTypes.Sent };
            f.Invites.Setup(x => x.GetInvitationAsync(InviteId)).ReturnsAsync(invite);
            f.Email.Setup(x => x.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                    Org, Actor, It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync(InvokeResult.Success);
            f.Invites.Setup(x => x.UpdateInvitationAsync(invite)).Returns(Task.CompletedTask);

            var result = await f.Organizations().ResendInvitationAsync(InviteId, Org, Actor);

            Assert.That(result.Successful, Is.True);
            Assert.That(invite.Status, Is.EqualTo(Invitation.StatusTypes.Resent));
            f.Email.Verify(x => x.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                Org, Actor, It.IsAny<string>(), It.IsAny<string>()), Times.Once);
            f.Invites.Verify(x => x.UpdateInvitationAsync(invite), Times.Once);
        }

        [TestCase("ordinary", false)]
        [TestCase("removed", false)]
        [TestCase("disabled", false)]
        [TestCase("anonymous", false)]
        [TestCase("device", false)]
        [TestCase("allowed", true)]
        public async Task AdministrativeCreationPreauthorizationUsesLiveMembership(string scenario, bool expected)
        {
            var f = new Fixture(scenario);
            Assert.That((await f.Accounts().AuthorizeOrganizationAdministratorAsync(Org, Actor)).Successful, Is.EqualTo(expected));
            f.Repo.Verify(x => x.UpdateAsync(It.IsAny<AppUser>()), Times.Never);
        }
    }
}
