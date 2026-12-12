using LagoVista.AspNetCore.Identity.Managers;
using LagoVista.Core.Models;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.UserAdmin.Models.Orgs;
using LagoVista.UserAdmin.Models.Users;
using Moq;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;

namespace LagoVista.UserAdmin.Auth.Tests
{
    [TestFixture]
    public class SharedPrivilegeClaimsTests
    {
        private const string OwnerId = "ACDC1BADF00D1CAFEF12CE0FF55F2B01";
        private const string OrdinaryId = "11111111111111111111111111111111";
        private const string OrgId = "22222222222222222222222222222222";
        private static AppUser User() => new AppUser("test@example.invalid", "Test", "User")
        {
            Id = "33333333333333333333333333333333",
            CurrentOrganization = new OrganizationSummary { Id = OrgId, Text = "Test org", Namespace = "testorg" }
        };
        private static EntityHeader Role(string id) => new EntityHeader { Id = id, Key = "testrole", Text = "Test role" };
        private static ClaimsFactory Factory() => new ClaimsFactory(Mock.Of<IAdminLogger>());
        private static string Value(List<Claim> claims, string type) => claims.Single(c => c.Type == type).Value;

        [TestCase("missing", false)]
        [TestCase("empty", false)]
        [TestCase("ordinary", false)]
        [TestCase("owner", true)]
        [TestCase("mixed", true)]
        public void BothOverloadsRequireActualOwnerRole(string scenario, bool expected)
        {
            var user = User();
            user.CurrentOrganizationRoles = scenario switch
            {
                "missing" => null,
                "empty" => new List<EntityHeader>(),
                "ordinary" => new List<EntityHeader> { Role(OrdinaryId) },
                "owner" => new List<EntityHeader> { Role(OwnerId) },
                _ => new List<EntityHeader> { Role(OrdinaryId), Role(OwnerId) }
            };
            var factory = Factory();
            foreach (var claims in new[] { factory.GetClaims(user), factory.GetClaims(user, EntityHeader.Create(OrgId, "Test org"), false, false) })
            {
                Assert.That(Value(claims, ClaimsFactory.IsOrgAdmin), Is.EqualTo(expected.ToString()));
                Assert.That(Value(claims, ClaimsFactory.IsFinancceAdmin), Is.EqualTo(expected.ToString()));
                Assert.That(Value(claims, ClaimsFactory.IsSystemAdmin), Is.EqualTo(Boolean.FalseString));
            }
        }

        [Test]
        public void ExplicitOrganizationDoesNotInheritOwnerPrivilegeFromAnotherOrg()
        {
            var user = User();
            user.CurrentOrganizationRoles = new List<EntityHeader> { Role(OwnerId) };
            var claims = Factory().GetClaims(user, EntityHeader.Create(OrdinaryId, "Other org"), false, false);
            Assert.That(Value(claims, ClaimsFactory.IsOrgAdmin), Is.EqualTo(Boolean.FalseString));
            Assert.That(Value(claims, ClaimsFactory.IsFinancceAdmin), Is.EqualTo(Boolean.FalseString));
        }

        [Test]
        public void ExplicitPrivilegesArePreserved()
        {
            var user = User();
            user.IsOrgAdmin = true;
            user.IsFinanceAdmin = true;
            user.IsSystemAdmin = true;
            user.IsAppBuilder = true;
            user.IsCustomerAdmin = true;
            var factory = Factory();
            foreach (var claims in new[] { factory.GetClaims(user), factory.GetClaims(user, EntityHeader.Create(OrgId, "Test org"), true, true) })
                foreach (var type in new[] { ClaimsFactory.IsOrgAdmin, ClaimsFactory.IsFinancceAdmin, ClaimsFactory.IsSystemAdmin, ClaimsFactory.IsAppBuilder, ClaimsFactory.IsCustomerAdmin })
                    Assert.That(Value(claims, type), Is.EqualTo(Boolean.TrueString));
        }

        [TestCase(null, false)]
        [TestCase("False", false)]
        [TestCase("not-a-bool", false)]
        [TestCase("True", true)]
        [TestCase("true", true)]
        public void PrivilegeRequiresExplicitTrue(string value, bool expected)
        {
            var identity = new ClaimsIdentity("test");
            if (value != null) identity.AddClaim(new Claim(ClaimsFactory.IsSystemAdmin, value));
            Assert.That(ClaimsFactory.HasPrivilegeClaim(new ClaimsPrincipal(identity), ClaimsFactory.IsSystemAdmin), Is.EqualTo(expected));
        }

        [Test]
        public void ConflictingUnauthenticatedAndRestrictedClaimsAreDenied()
        {
            var type = ClaimsFactory.IsSystemAdmin;
            var privilege = new Claim(type, "True");
            var scenarios = new[]
            {
                new ClaimsPrincipal(new ClaimsIdentity(new[] { privilege })),
                new ClaimsPrincipal(new ClaimsIdentity(new[] { privilege, new Claim(type, "False") }, "test")),
                new ClaimsPrincipal(new ClaimsIdentity(new[] { privilege, new Claim(type, "True") }, "test")),
                new ClaimsPrincipal(new ClaimsIdentity(new[] { privilege, new Claim(ClaimsFactory.Anonymous, "True") }, "test")),
                new ClaimsPrincipal(new ClaimsIdentity(new[] { privilege, new Claim(ClaimsFactory.IsUserDevice, "True") }, "test")),
                new ClaimsPrincipal(new ClaimsIdentity(new[] { privilege, new Claim(ClaimsFactory.IdentityStage, ClaimsFactory.VisitorIdentityStage) }, "test")),
                new ClaimsPrincipal(new ClaimsIdentity(new[] { privilege, new Claim(ClaimsFactory.IdentityStage, ClaimsFactory.ProvisionalIdentityStage) }, "test")),
                new ClaimsPrincipal(new ClaimsIdentity(new[] { privilege, new Claim(ClaimsFactory.Logintype, "DeviceOwnerUser") }, "test")),
                new ClaimsPrincipal(new[] { new ClaimsIdentity("test"), new ClaimsIdentity(new[] { privilege }) })
            };
            foreach (var principal in scenarios)
                Assert.That(ClaimsFactory.HasPrivilegeClaim(principal, type), Is.False);
        }
    }
}
