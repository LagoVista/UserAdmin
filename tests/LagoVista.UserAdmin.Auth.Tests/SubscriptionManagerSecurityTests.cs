using LagoVista.Core;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Models;
using LagoVista.Core.Validation;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.UserAdmin.Interfaces.Managers;
using LagoVista.UserAdmin.Interfaces.Repos.Orgs;
using LagoVista.UserAdmin.Interfaces.Repos.Users;
using LagoVista.UserAdmin.Managers;
using LagoVista.UserAdmin.Models.Orgs;
using LagoVista.UserAdmin.Models.Users;
using Moq;
using NUnit.Framework;
using System;
using System.Threading.Tasks;

namespace LagoVista.UserAdmin.Auth.Tests
{
    [TestFixture]
    public sealed class SubscriptionManagerSecurityTests
    {
        private const string OrgId = "11111111111111111111111111111111";
        private const string ActorId = "22222222222222222222222222222222";
        private const string ForeignOrgId = "33333333333333333333333333333333";
        private const string AttackerId = "44444444444444444444444444444444";
        private static EntityHeader Org => EntityHeader.Create(OrgId, "Test organization");
        private static EntityHeader Actor => EntityHeader.Create(ActorId, "Organization administrator");
        private static EntityHeader Attacker => EntityHeader.Create(AttackerId, "Untrusted caller");

        private sealed class Fixture
        {
            internal readonly Mock<ISubscriptionRepo> Subscriptions = new();
            internal readonly Mock<ISubscriptionResourceRepo> Resources = new();
            internal readonly Mock<ISecureStorage> SecureStorage = new();
            internal readonly Mock<IPaymentCustomers> Payments = new();
            internal readonly Mock<IAppUserRepo> Users = new();
            internal readonly Mock<IOrgUserRepo> Memberships = new();
            internal readonly Mock<IOrganizationRepo> Organizations = new();
            internal readonly Mock<ISecurity> Security = new();
            internal readonly AppUser Admin = new AppUser("admin@example.invalid", "admin", "Admin")
            {
                Id = ActorId,
                LoginType = LoginTypes.AppUser
            };

            internal Fixture(bool isAdmin = true)
            {
                Users.Setup(x => x.FindByIdAsync(ActorId)).ReturnsAsync(Admin);
                Memberships.Setup(x => x.GetOrgUserAsync(OrgId, ActorId)).ReturnsAsync(
                    new OrgUser(OrgId, ActorId) { IsOrgAdmin = isAdmin });
            }

            internal SubscriptionManager Create() => new SubscriptionManager(
                Subscriptions.Object, SecureStorage.Object, Mock.Of<IDependencyManager>(),
                Payments.Object, Users.Object, Memberships.Object, Organizations.Object,
                Resources.Object, Security.Object, Mock.Of<IAdminLogger>(), Mock.Of<IAppConfig>());
        }

        [Test]
        public async Task SubscriptionCreationRequiresLiveOrganizationAdministratorBeforeFinancialSideEffects()
        {
            var f = new Fixture(isAdmin: false);
            var subscription = new Subscription { Name = "Paid subscription", Key = "paid" };

            var result = await f.Create().AddSubscriptionAsync(subscription, Org, Actor);

            Assert.That(result.Successful, Is.False);
            f.Payments.Verify(x => x.CreateCustomerAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            f.SecureStorage.Verify(x => x.AddSecretAsync(It.IsAny<EntityHeader>(), It.IsAny<string>()), Times.Never);
            f.Subscriptions.Verify(x => x.AddSubscriptionAsync(It.IsAny<Subscription>(), It.IsAny<EntityHeader>(), It.IsAny<EntityHeader>()), Times.Never);
        }

        [Test]
        public async Task SubscriptionCreationUsesServerOwnedOrganizationAndAuditIdentity()
        {
            var f = new Fixture();
            var subscription = new Subscription { Name = "Trial", Key = Subscription.SubscriptionKey_Trial,
                CreatedBy = Attacker, LastUpdatedBy = Attacker };

            Subscription stored = null;
            f.Subscriptions.Setup(x => x.GetTrialSubscriptionAsync(OrgId, Org, Actor)).ReturnsAsync((Subscription)null);
            f.Subscriptions.Setup(x => x.AddSubscriptionAsync(It.IsAny<Subscription>(), Org, Actor))
                .Callback<Subscription, EntityHeader, EntityHeader>((value, org, user) => stored = value)
                .Returns(Task.CompletedTask);

            var result = await f.Create().AddSubscriptionAsync(subscription, Org, Actor);

            Assert.That(result.Successful, Is.True);
            Assert.That(stored, Is.SameAs(subscription));
            Assert.That(stored.OwnerOrganization.Id, Is.EqualTo(OrgId));
            Assert.That(stored.CreatedBy.Id, Is.EqualTo(ActorId));
            Assert.That(stored.LastUpdatedBy.Id, Is.EqualTo(ActorId));
            f.Subscriptions.Verify(x => x.AddSubscriptionAsync(subscription, Org, Actor), Times.Once);
        }

        [Test]
        public async Task ProvisionalBootstrapRemainsAvailableWithoutOrganizationAdminMembership()
        {
            var f = new Fixture(isAdmin: false);
            var subscription = new Subscription
            {
                Name = "Provisional",
                Key = Subscription.SubscriptionKey_Provisional
            };
            f.Subscriptions.Setup(x => x.GetSubscriptionAsync(subscription.Id, Org, Actor))
                .ReturnsAsync((Subscription)null);
            f.Subscriptions.Setup(x => x.AddSubscriptionAsync(subscription, Org, Actor))
                .Returns(Task.CompletedTask);
            f.Organizations.Setup(x => x.GetOrganizationAsync(OrgId))
                .ReturnsAsync(new Organization
                {
                    Id = OrgId,
                    Name = "Test organization",
                    Namespace = "testorg",
                    DefaultSubscription = EntityHeader.Create(subscription.Id.ToString(), "Provisional")
                });
            f.Users.Setup(x => x.FindByIdAsync(ActorId)).ReturnsAsync(new AppUser("bootstrap@example.invalid", "bootstrap", "Bootstrap")
            {
                Id = ActorId,
                LoginType = LoginTypes.DeviceOwner,
                IsAnonymous = true
            });

            var result = await f.Create().EnsureProvisionalSubscriptionAsync(subscription, Org, Actor);

            Assert.That(result.Successful, Is.True);
            f.Subscriptions.Verify(x => x.AddSubscriptionAsync(subscription, Org, Actor), Times.Once);
            f.Memberships.Verify(x => x.GetOrgUserAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Test]
        public async Task SubscriptionUpdateRequiresAdministratorBeforeLoadingOrChangingPayment()
        {
            var f = new Fixture(isAdmin: false);
            var result = await f.Create().UpdateSubscriptionAsync(new Subscription(), Org, Actor);

            Assert.That(result.Successful, Is.False);
            f.Subscriptions.Verify(x => x.GetSubscriptionAsync(It.IsAny<GuidString36>(), It.IsAny<EntityHeader>(), It.IsAny<EntityHeader>()), Times.Never);
            f.Payments.Verify(x => x.CreateCustomerAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            f.Payments.Verify(x => x.AddPaymentSource(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            f.SecureStorage.Verify(x => x.AddSecretAsync(It.IsAny<EntityHeader>(), It.IsAny<string>()), Times.Never);
            f.Subscriptions.Verify(x => x.UpdateSubscriptionAsync(It.IsAny<Subscription>(), It.IsAny<EntityHeader>(), It.IsAny<EntityHeader>()), Times.Never);
        }

        [Test]
        public async Task SubscriptionUpdateRejectsForeignPersistedOwnershipBeforePaymentSideEffects()
        {
            var f = new Fixture();
            var old = new Subscription
            {
                OwnerOrganization = EntityHeader.Create(ForeignOrgId, "Foreign organization"),
                PaymentAccountId = "customer-original",
                PaymentTokenSecretId = "secret-original"
            };
            var submitted = new Subscription { Id = old.Id, PaymentToken = "synthetic-payment-token" };
            f.Subscriptions.Setup(x => x.GetSubscriptionAsync(old.Id, Org, Actor)).ReturnsAsync(old);

            var result = await f.Create().UpdateSubscriptionAsync(submitted, Org, Actor);

            Assert.That(result.Successful, Is.False);
            f.Payments.Verify(x => x.CreateCustomerAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            f.Payments.Verify(x => x.AddPaymentSource(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            f.SecureStorage.Verify(x => x.AddSecretAsync(It.IsAny<EntityHeader>(), It.IsAny<string>()), Times.Never);
            f.Subscriptions.Verify(x => x.UpdateSubscriptionAsync(It.IsAny<Subscription>(), It.IsAny<EntityHeader>(), It.IsAny<EntityHeader>()), Times.Never);
        }

        [Test]
        public async Task SubscriptionUpdatePreservesPersistedOwnerAndPaymentReferences()
        {
            var f = new Fixture();
            var creator = EntityHeader.Create(AttackerId, "Original creator");
            var old = new Subscription
            {
                OwnerOrganization = Org,
                CreatedBy = creator,
                CreationDate = UtcTimestamp.Now,
                LastUpdatedBy = Actor,
                LastUpdatedDate = UtcTimestamp.Now,
                PaymentAccountId = "customer-original",
                PaymentAccountType = "stripe",
                PaymentTokenCustomerId = "payment-customer-original",
                PaymentTokenSecretId = "secret-original",
                PaymentToken = "synthetic-existing-payment-token",
                PaymentTokenStatus = Subscription.PaymentTokenStatus_OK,
                Status = Subscription.Status_OK,
                IsActive = true,
                ActiveDate = CalendarDate.Today()
            };
            var submitted = new Subscription
            {
                Id = old.Id,
                OwnerOrganization = Org,
                CreatedBy = Attacker,
                PaymentAccountId = "customer-attacker",
                PaymentAccountType = "attacker-provider",
                PaymentTokenCustomerId = "attacker-payment-customer",
                PaymentTokenSecretId = "secret-attacker",
                PaymentToken = "synthetic-existing-payment-token",
                Name = "Updated subscription",
                Key = "standard",
                Start = CalendarDate.Today()
            };
            Subscription stored = null;
            f.Subscriptions.Setup(x => x.GetSubscriptionAsync(old.Id, Org, Actor)).ReturnsAsync(old);
            f.Subscriptions.Setup(x => x.UpdateSubscriptionAsync(It.IsAny<Subscription>(), Org, Actor))
                .Callback<Subscription, EntityHeader, EntityHeader>((value, org, user) => stored = value)
                .Returns(Task.CompletedTask);

            submitted.OwnerOrganization = old.OwnerOrganization;
            submitted.CreatedBy = old.CreatedBy;
            submitted.CreationDate = old.CreationDate;
            submitted.LastUpdatedBy = Actor;
            submitted.LastUpdatedDate = UtcTimestamp.Now;
            var validation = LagoVista.Core.Validation.Validator.Validate(submitted, LagoVista.Core.Validation.Actions.Update);
            Assert.That(validation.Successful, Is.True, validation.ErrorSummary?.Message);

            var result = await f.Create().UpdateSubscriptionAsync(submitted, Org, Actor);

            Assert.That(result.Successful, Is.True);
            Assert.That(stored.OwnerOrganization.Id, Is.EqualTo(OrgId));
            Assert.That(stored.CreatedBy.Id, Is.EqualTo(AttackerId));
            Assert.That(stored.PaymentAccountId, Is.EqualTo("customer-original"));
            Assert.That(stored.PaymentAccountType, Is.EqualTo("stripe"));
            Assert.That(stored.PaymentTokenCustomerId, Is.EqualTo("payment-customer-original"));
            Assert.That(stored.PaymentTokenSecretId, Is.EqualTo("secret-original"));
            Assert.That(stored.Name, Is.EqualTo("Updated subscription"));
        }

        [Test]
        public async Task PaymentSecretReplacementPersistsNewReferenceBeforeRemovingOldSecret()
        {
            var f = new Fixture();
            var old = new Subscription
            {
                OwnerOrganization = Org,
                CreatedBy = Actor,
                CreationDate = UtcTimestamp.Now,
                LastUpdatedBy = Actor,
                LastUpdatedDate = UtcTimestamp.Now,
                PaymentAccountId = "customer-original",
                PaymentTokenSecretId = "secret-original",
                PaymentTokenStatus = Subscription.PaymentTokenStatus_OK,
                Status = Subscription.Status_OK
            };
            var submitted = new Subscription
            {
                Id = old.Id,
                Name = "Updated subscription",
                Key = "standard",
                Start = CalendarDate.Today(),
                PaymentToken = "synthetic-new-payment-token"
            };
            var order = new System.Collections.Generic.List<string>();
            f.Subscriptions.Setup(x => x.GetSubscriptionAsync(old.Id, Org, Actor)).ReturnsAsync(old);
            f.Payments.Setup(x => x.CreateCustomerAsync(old.Id.ToString(), "synthetic-new-payment-token"))
                .Callback(() => order.Add("payment"))
                .ReturnsAsync(InvokeResult<string>.Create("customer-new"));
            f.SecureStorage.Setup(x => x.AddSecretAsync(Org, "synthetic-new-payment-token"))
                .Callback(() => order.Add("secret-add"))
                .ReturnsAsync(InvokeResult<string>.Create("secret-new"));
            f.Subscriptions.Setup(x => x.UpdateSubscriptionAsync(submitted, Org, Actor))
                .Callback(() => order.Add("persist"))
                .Returns(Task.CompletedTask);
            f.SecureStorage.Setup(x => x.RemoveSecretAsync(Org, "secret-original"))
                .Callback(() => order.Add("secret-remove"))
                .ReturnsAsync(InvokeResult.Success);

            var result = await f.Create().UpdateSubscriptionAsync(submitted, Org, Actor);

            Assert.That(result.Successful, Is.True);
            Assert.That(order, Is.EqualTo(new[] { "payment", "secret-add", "persist", "secret-remove" }));
            Assert.That(submitted.PaymentTokenSecretId, Is.EqualTo("secret-new"));
            Assert.That(submitted.PaymentAccountId, Is.EqualTo("customer-new"));
            Assert.That(submitted.PaymentToken, Is.Null);
        }
    }
}
