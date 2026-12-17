using LagoVista.Core;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Models;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.UserAdmin.Interfaces.Managers;
using LagoVista.UserAdmin.Interfaces.Repos.Orgs;
using LagoVista.UserAdmin.Interfaces.Repos.Users;
using LagoVista.UserAdmin.Managers;
using LagoVista.UserAdmin.Models.Orgs;
using Moq;
using NUnit.Framework;
using System.Threading.Tasks;

namespace LagoVista.UserAdmin.Tests.SubscriptionTests
{
    [TestFixture]
    public class SubscriptionDeletionTargetTests
    {
        [Test]
        public async Task DeletesTheAuthorizedTargetRatherThanTheCallersOrganization()
        {
            var callerOrg = EntityHeader.Create("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", "Administrator Org");
            var user = EntityHeader.Create("BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB", "Administrator");
            const string targetId = "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC";
            var target = new Organization { Id = targetId, Name = "Target Org" };
            var organizations = new Mock<IOrganizationRepo>();
            organizations.Setup(r => r.HasBillingRecords(targetId)).ReturnsAsync(false);
            organizations.Setup(r => r.GetOrganizationAsync(targetId)).ReturnsAsync(target);
            var subscriptions = new Mock<ISubscriptionRepo>(MockBehavior.Strict);
            subscriptions.Setup(r => r.DeleteSubscriptionsForOrgAsync(
                It.Is<EntityHeader>(h => h.Id == targetId), user)).Returns(Task.CompletedTask);
            var security = new Mock<ISecurity>(MockBehavior.Strict);
            security.Setup(s => s.AuthorizeAsync(user, callerOrg, "DeleteAllSubscriptions", target))
                .Returns(Task.CompletedTask);

            var manager = new SubscriptionManager(subscriptions.Object, Mock.Of<ISecureStorage>(),
                Mock.Of<IDependencyManager>(), Mock.Of<IPaymentCustomers>(), Mock.Of<IAppUserRepo>(),
                organizations.Object, Mock.Of<ISubscriptionResourceRepo>(), security.Object,
                Mock.Of<IAdminLogger>(), Mock.Of<IAppConfig>());

            var result = await manager.DeleteSubscriptionsForOrgAsync(targetId, callerOrg, user);
            Assert.That(result.Successful, Is.True);
            subscriptions.Verify(r => r.DeleteSubscriptionsForOrgAsync(
                It.Is<EntityHeader>(h => h.Id == targetId), user), Times.Once);
            subscriptions.Verify(r => r.DeleteSubscriptionsForOrgAsync(
                It.Is<EntityHeader>(h => h.Id == callerOrg.Id), user), Times.Never);
            security.Verify(s => s.AuthorizeAsync(user, callerOrg, "DeleteAllSubscriptions", target), Times.Once);
        }

        [Test]
        public async Task RefusesDeletionWhenTargetHasBillingRecords()
        {
            var callerOrg = EntityHeader.Create("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", "Administrator Org");
            var user = EntityHeader.Create("BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB", "Administrator");
            const string targetId = "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC";
            var organizations = new Mock<IOrganizationRepo>();
            organizations.Setup(r => r.HasBillingRecords(targetId)).ReturnsAsync(true);
            var subscriptions = new Mock<ISubscriptionRepo>(MockBehavior.Strict);
            var manager = new SubscriptionManager(subscriptions.Object, Mock.Of<ISecureStorage>(),
                Mock.Of<IDependencyManager>(), Mock.Of<IPaymentCustomers>(), Mock.Of<IAppUserRepo>(),
                organizations.Object, Mock.Of<ISubscriptionResourceRepo>(), Mock.Of<ISecurity>(),
                Mock.Of<IAdminLogger>(), Mock.Of<IAppConfig>());

            var result = await manager.DeleteSubscriptionsForOrgAsync(targetId, callerOrg, user);
            Assert.That(result.Successful, Is.False);
            subscriptions.Verify(r => r.DeleteSubscriptionsForOrgAsync(
                It.IsAny<EntityHeader>(), It.IsAny<EntityHeader>()), Times.Never);
        }
    }
}
