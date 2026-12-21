using LagoVista.AspNetCore.Identity.Interfaces;
using LagoVista.AspNetCore.Identity.Services;
using LagoVista.AspNetCore.Identity.Managers;
using LagoVista.Core;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Models;
using LagoVista.Core.Validation;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.UserAdmin.Interfaces;
using LagoVista.UserAdmin.Interfaces.Managers;
using LagoVista.UserAdmin.Interfaces.Repos.Security;
using LagoVista.UserAdmin.Models.Security;
using LagoVista.UserAdmin.Models.Users;
using Microsoft.AspNetCore.Identity;
using Moq;
using NUnit.Framework;
using LagoVista.UserAdmin.Managers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;


namespace LagoVista.UserAdmin.Auth.Tests
{
    [TestFixture, Category("OAuthProviderContract")]
    public class OAuthProviderContractTests
    {
        private static ExternalLoginManager Manager()
        {
            var users = new Mock<UserManager<AppUser>>(Mock.Of<IUserStore<AppUser>>(), null, null, null, null, null, null, null, null);
            var login = new Mock<SignInManager<AppUser>>(users.Object, Mock.Of<Microsoft.AspNetCore.Http.IHttpContextAccessor>(),
                Mock.Of<IUserClaimsPrincipalFactory<AppUser>>(), null, null, null, null);
            return new ExternalLoginManager(Mock.Of<ITwitterAuthService>(), login.Object, Mock.Of<IAppConfig>(),
                Mock.Of<IUserVerficationManager>(), Mock.Of<IAuthTokenManager>(), Mock.Of<IOrganizationManager>(),
                Mock.Of<IAdminLogger>(), Mock.Of<IAuthenticationLogManager>(), Mock.Of<IUserRegistrationManager>(), Mock.Of<IAppUserManager>());
        }

        private static ExternalLoginInfo Ticket(string provider, bool subject, bool tokens = true)
        {
            var claims = new List<Claim> { new Claim(ClaimTypes.Name, "Sample"), new Claim(ClaimTypes.Email, "sample@example.invalid"),
                new Claim(ClaimTypes.GivenName, "First"), new Claim(ClaimTypes.Surname, "Last") };
            if (subject) claims.Add(new Claim(ClaimTypes.NameIdentifier, "subject-1"));
            if (provider == "Twitter" && tokens)
            {
                claims.Add(new Claim(ClaimsFactory.OAuthToken, "fixture-only"));
                claims.Add(new Claim(ClaimsFactory.OAuthTokenVerifier, "fixture-verifier"));
            }
            return new ExternalLoginInfo(new ClaimsPrincipal(new ClaimsIdentity(claims, provider)), provider, "subject-1", provider);
        }

        [TestCase("Microsoft")]
        [TestCase("GitHub")]
        [TestCase("LinkedIn")]
        [TestCase("Google")]
        [TestCase("Twitter")]
        public async Task MapsProviderAndSubject(string provider)
        {
            var mapped = await Manager().GetExternalLoginAsync(Ticket(provider, true));
            Assert.That(mapped.Provider.Value.ToString(), Is.EqualTo(provider));
            Assert.That(mapped.Id, Is.EqualTo("subject-1"));
            Assert.That(mapped.Email, Is.EqualTo("sample@example.invalid"));
            Assert.That(mapped.FirstName, Is.EqualTo(provider == "Twitter" ? "Sample" : "First"));
            Assert.That(mapped.LastName, Is.EqualTo(provider == "Twitter" ? "" : "Last"));
        }

        [TestCase("Microsoft")]
        [TestCase("GitHub")]
        [TestCase("LinkedIn")]
        [TestCase("Google")]
        [TestCase("Twitter")]
        public void RejectsMissingSubject(string provider)
        {
            Assert.ThrowsAsync<InvalidDataException>(() => Manager().GetExternalLoginAsync(Ticket(provider, false)));
        }

        [Test]
        public void TwitterRequiresTokenClaims()
        {
            Assert.ThrowsAsync<InvalidDataException>(() => Manager().GetExternalLoginAsync(Ticket("Twitter", true, false)));
        }

        [Test]
        public void RejectsUnknownProvider()
        {
            Assert.ThrowsAsync<ArgumentNullException>(() => Manager().GetExternalLoginAsync(Ticket("Unknown", true)));
        }
    }
}
