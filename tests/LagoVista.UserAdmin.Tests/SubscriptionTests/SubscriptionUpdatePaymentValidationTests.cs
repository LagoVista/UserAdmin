using LagoVista.Core;
using LagoVista.Core.Exceptions;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Models;
using LagoVista.Core.Validation;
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
    public class SubscriptionUpdatePaymentValidationTests
    {
        private static readonly EntityHeader Org = EntityHeader.Create("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", "Organization");
        private static readonly EntityHeader User = EntityHeader.Create("BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB", "User");

        private static Subscription Ordinary()
        {
            return new Subscription
            {
                Name = "Ordinary subscription", Key = "ordinary",
                Start = "2027-01-01", OwnerOrganization = Org, CreatedBy = User, LastUpdatedBy = User,
                Status = Subscription.Status_NoPaymentDetails, PaymentTokenStatus = Subscription.PaymentTokenStatus_Empty
            };
        }

        private static SubscriptionManager Manager(Mock<ISubscriptionRepo> repo, Mock<ISecurity> security,
            Mock<IPaymentCustomers> payments, Mock<ISecureStorage> storage)
        {
            return new SubscriptionManager(repo.Object, storage.Object, Mock.Of<IDependencyManager>(),
                payments.Object, Mock.Of<IAppUserRepo>(), Mock.Of<IOrganizationRepo>(),
                Mock.Of<ISubscriptionResourceRepo>(), security.Object, Mock.Of<IAdminLogger>(), Mock.Of<IAppConfig>());
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        public async Task OrdinaryUpdateWithoutNewPaymentTokenPersistsPlanAndMetadata(string token)
        {
            var existing = Ordinary();
            var updated = Ordinary();
            updated.Id = existing.Id;
            updated.Name = "Forever Free";
            updated.Description = "Monthly plan";
            updated.SubscriptionLevel = EntityHeader.Create("908a95c9-0a03-4e59-9136-734123836618", "Forever Free");
            updated.PaymentToken = token;
            updated.IsActive = true;
            updated.ActiveDate = "2027-01-01";
            var repo = new Mock<ISubscriptionRepo>(MockBehavior.Strict);
            var security = new Mock<ISecurity>(MockBehavior.Strict);
            var payments = new Mock<IPaymentCustomers>(MockBehavior.Strict);
            var storage = new Mock<ISecureStorage>(MockBehavior.Strict);
            security.Setup(s => s.AuthorizeAsync(User, Org, "updateSubscription", updated)).Returns(Task.CompletedTask);
            repo.Setup(r => r.GetSubscriptionAsync(updated.Id, Org, User)).ReturnsAsync(existing);
            repo.Setup(r => r.UpdateSubscriptionAsync(updated, Org, User)).Returns(Task.CompletedTask);

            var result = await Manager(repo, security, payments, storage).UpdateSubscriptionAsync(updated, Org, User);

            Assert.That(result.Successful, Is.True);
            repo.Verify(r => r.UpdateSubscriptionAsync(It.Is<Subscription>(s =>
                s.SubscriptionLevel.Id == updated.SubscriptionLevel.Id && s.IsActive &&
                s.Name == "Forever Free" && s.Description == "Monthly plan" &&
                s.Status == Subscription.Status_NoPaymentDetails &&
                s.PaymentTokenStatus == Subscription.PaymentTokenStatus_Empty), Org, User), Times.Once);
            security.Verify(s => s.AuthorizeAsync(User, Org, "updateSubscription", updated), Times.Once);
            payments.VerifyNoOtherCalls();
            storage.VerifyNoOtherCalls();
        }

        [Test]
        public async Task OrdinaryUpdateWithNewPaymentTokenRetainsPaymentSetup()
        {
            var previous = Ordinary();
            var updated = Ordinary();
            updated.Id = previous.Id;
            updated.PaymentToken = "mock-payment-token";
            var repo = new Mock<ISubscriptionRepo>(MockBehavior.Strict);
            var security = new Mock<ISecurity>(MockBehavior.Strict);
            var payments = new Mock<IPaymentCustomers>(MockBehavior.Strict);
            var storage = new Mock<ISecureStorage>(MockBehavior.Strict);
            security.Setup(s => s.AuthorizeAsync(User, Org, "updateSubscription", updated)).Returns(Task.CompletedTask);
            repo.Setup(r => r.GetSubscriptionAsync(updated.Id, Org, User)).ReturnsAsync(previous);
            payments.Setup(p => p.CreateCustomerAsync(updated.Id.ToString(), "mock-payment-token"))
                .ReturnsAsync(InvokeResult<string>.Create("mock-customer-reference"));
            storage.Setup(s => s.AddSecretAsync(Org, "mock-payment-token"))
                .ReturnsAsync(InvokeResult<string>.Create("mock-secret-reference"));
            repo.Setup(r => r.UpdateSubscriptionAsync(updated, Org, User)).Returns(Task.CompletedTask);

            var result = await Manager(repo, security, payments, storage).UpdateSubscriptionAsync(updated, Org, User);

            Assert.That(result.Successful, Is.True);
            Assert.That(updated.PaymentToken, Is.Null);
            Assert.That(updated.PaymentAccountId, Is.EqualTo("mock-customer-reference"));
            Assert.That(updated.PaymentTokenSecretId, Is.EqualTo("mock-secret-reference"));
            Assert.That(updated.PaymentTokenStatus, Is.EqualTo(Subscription.PaymentTokenStatus_OK));
            Assert.That(updated.Status, Is.EqualTo(Subscription.Status_OK));
            payments.Verify(p => p.CreateCustomerAsync(updated.Id.ToString(), "mock-payment-token"), Times.Once);
            storage.Verify(s => s.AddSecretAsync(Org, "mock-payment-token"), Times.Once);
            repo.Verify(r => r.UpdateSubscriptionAsync(updated, Org, User), Times.Once);
        }

        [Test]
        public void TrialUpdateStillRejectedWithoutPaymentToken()
        {
            var existing = Ordinary();
            var updated = Ordinary();
            updated.Id = existing.Id;
            updated.Key = Subscription.SubscriptionKey_Trial;
            var repo = new Mock<ISubscriptionRepo>(MockBehavior.Strict);
            var security = new Mock<ISecurity>(MockBehavior.Strict);
            var payments = new Mock<IPaymentCustomers>(MockBehavior.Strict);
            var storage = new Mock<ISecureStorage>(MockBehavior.Strict);
            security.Setup(s => s.AuthorizeAsync(User, Org, "updateSubscription", updated)).Returns(Task.CompletedTask);
            repo.Setup(r => r.GetSubscriptionAsync(updated.Id, Org, User)).ReturnsAsync(existing);

            Assert.ThrowsAsync<ValidationException>(async () =>
                await Manager(repo, security, payments, storage).UpdateSubscriptionAsync(updated, Org, User));
            repo.Verify(r => r.UpdateSubscriptionAsync(It.IsAny<Subscription>(), Org, User), Times.Never);
            payments.VerifyNoOtherCalls();
            storage.VerifyNoOtherCalls();
        }
    }
}
