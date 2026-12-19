using System.Linq;
using LagoVista.UserAdmin.Interfaces.REpos.Account;
using LagoVista.UserAdmin.Models.Users;
using NUnit.Framework;

namespace LagoVista.UserAdmin.Auth.Tests
{
    [TestFixture]
    public class AuthScenarioPreparationTests
    {
        [Test]
        public void UserAdminDoesNotShipFixturePreparationOrTokenAccess()
        {
            Assert.That(typeof(IMagicLinkManager).GetMethods().Any(method => method.Name.Contains("ForTesting")), Is.False);
            Assert.That(typeof(IMagicLinkManager).Assembly.GetType("LagoVista.UserAdmin.Managers.AppUserTestingManager"), Is.Null);
            Assert.That(typeof(AppUser).Assembly.GetType("LagoVista.UserAdmin.Models.Testing.TestUserSeed"), Is.Null);
        }
    }
}
