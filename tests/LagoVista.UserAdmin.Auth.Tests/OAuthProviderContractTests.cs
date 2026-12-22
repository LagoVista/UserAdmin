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
        [Test]
        public void SyntheticRegistrationUsesStableProviderKeyOnlyInDevelopment()
        {
            var resolver = typeof(PendingIdentityResolutionService).Assembly
                .GetType("LagoVista.UserAdmin.Managers.UserRegistrationManager", true)
                .GetMethod("ResolveUserName", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            string Resolve(ExternalLogin external, bool development) =>
                (string)resolver.Invoke(null, new object[] { null, external, development });
            var subject = "fixture-" + Guid.NewGuid().ToString("N");
            var login = new ExternalLogin
            {
                Provider = EntityHeader<ExternalLoginTypes>.Create(ExternalLoginTypes.SLTesting),
                UserName = subject, Id = subject
            };
            Assert.That(Resolve(login, true),
                Is.EqualTo(("usr_SLTesting_" + subject).ToUpperInvariant()));
            Assert.That(Resolve(login, false),
                Is.EqualTo($"usr_{login.Provider.Text}_{subject}".ToUpper()));
            login.Provider = EntityHeader<ExternalLoginTypes>.Create(ExternalLoginTypes.Microsoft);
            Assert.That(Resolve(login, true),
                Is.EqualTo($"usr_{login.Provider.Text}_{subject}".ToUpper()));
        }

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

        private static void Record(string scenario, string observed)
        {
            TestContext.Out.WriteLine("APTIX_AUTH_PROOF:auth.scenario.oauth-provider-contract." + scenario +
                ";auth|auth.test-binding.oauth-provider-contract|auth.flow.oauth-provider-contract|auth.transition.oauth-provider-contract." + scenario + ";" + observed);
        }

        [Test]
        public async Task MicrosoftMapsIdentity()
        {
            await MapsProviderAndSubject("Microsoft", "microsoft-maps-identity");
        }

        [Test]
        public void MicrosoftRejectsMissingSubject()
        {
            var error = Assert.ThrowsAsync<InvalidDataException>(() => Manager().GetExternalLoginAsync(Ticket("Microsoft", false)));
            Record("microsoft-rejects-missing-subject", error!.GetType().Name);
        }

        [Test]
        public async Task GitHubMapsIdentity()
        {
            await MapsProviderAndSubject("GitHub", "git-hub-maps-identity");
        }

        [Test]
        public void GitHubRejectsMissingSubject()
        {
            var error = Assert.ThrowsAsync<InvalidDataException>(() => Manager().GetExternalLoginAsync(Ticket("GitHub", false)));
            Record("git-hub-rejects-missing-subject", error!.GetType().Name);
        }

        [Test]
        public async Task LinkedInMapsIdentity()
        {
            await MapsProviderAndSubject("LinkedIn", "linked-in-maps-identity");
        }

        [Test]
        public void LinkedInRejectsMissingSubject()
        {
            var error = Assert.ThrowsAsync<InvalidDataException>(() => Manager().GetExternalLoginAsync(Ticket("LinkedIn", false)));
            Record("linked-in-rejects-missing-subject", error!.GetType().Name);
        }

        [Test]
        public async Task GoogleMapsIdentity()
        {
            await MapsProviderAndSubject("Google", "google-maps-identity");
        }

        [Test]
        public void GoogleRejectsMissingSubject()
        {
            var error = Assert.ThrowsAsync<InvalidDataException>(() => Manager().GetExternalLoginAsync(Ticket("Google", false)));
            Record("google-rejects-missing-subject", error!.GetType().Name);
        }

        [Test]
        public async Task TwitterMapsIdentity()
        {
            await MapsProviderAndSubject("Twitter", "twitter-maps-identity");
        }

        [Test]
        public void TwitterRejectsMissingSubject()
        {
            var error = Assert.ThrowsAsync<InvalidDataException>(() => Manager().GetExternalLoginAsync(Ticket("Twitter", false)));
            Record("twitter-rejects-missing-subject", error!.GetType().Name);
        }

        [Test]
        public void TwitterRequiresTokenClaims()
        {
            var error = Assert.ThrowsAsync<InvalidDataException>(() => Manager().GetExternalLoginAsync(Ticket("Twitter", true, false)));
            Record("twitter-requires-token-claims", error!.GetType().Name);
        }

        [Test]
        public void RejectsUnknownProvider()
        {
            var error = Assert.ThrowsAsync<ArgumentNullException>(() => Manager().GetExternalLoginAsync(Ticket("Unknown", true)));
            Record("rejects-unknown-provider", error!.GetType().Name);
        }

        private static async Task MapsProviderAndSubject(string provider, string scenario)
        {
            var mapped = await Manager().GetExternalLoginAsync(Ticket(provider, true));
            Assert.That(mapped.Provider.Value.ToString(), Is.EqualTo(provider));
            Assert.That(mapped.Id, Is.EqualTo("subject-1"));
            Assert.That(mapped.Email, Is.EqualTo("sample@example.invalid"));
            Assert.That(mapped.FirstName, Is.EqualTo(provider == "Twitter" ? "Sample" : "First"));
            Assert.That(mapped.LastName, Is.EqualTo(provider == "Twitter" ? "" : "Last"));
            Record(scenario, "Mapped" + mapped.Provider.Value.ToString());
        }
    }
}
