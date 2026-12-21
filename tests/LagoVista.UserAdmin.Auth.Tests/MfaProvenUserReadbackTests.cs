using LagoVista.Core.Interfaces;
using LagoVista.Core.Models;
using LagoVista.Core.Validation;
using LagoVista.UserAdmin.Authentication.Flows;
using LagoVista.UserAdmin.Interfaces.Managers;
using LagoVista.UserAdmin.Interfaces.Repos.Security;
using LagoVista.UserAdmin.Interfaces.Repos.Users;
using LagoVista.UserAdmin.Models.Auth;
using LagoVista.UserAdmin.Models.Users;
using Moq;
using NUnit.Framework;
using System.Threading.Tasks;

namespace LagoVista.UserAdmin.Auth.Tests
{
    [TestFixture]
    public class MfaProvenUserReadbackTests
    {
        private const string UserId = "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC";
        private const string ChallengeId = "EEEEEEEEEEEEEEEEEEEEEEEEEEEEEEEE";
        private const string Email = "user@example.test";

        [TestCase(false)]
        [TestCase(true)]
        public async Task SuccessfulProofReturnsFreshPersistedUser(bool recovery)
        {
            var harness = new Harness(recovery);
            var before = User();
            var after = User();
            after.LastTotpAcceptedTimeStep = 42;
            if (recovery)
            {
                after.TwoFactorEnabled = false;
                after.AuthenticatorKeySecretId = null;
                after.RecoveryCodesSecretId = "rotated";
            }

            harness.Users.SetupSequence(repo => repo.FindByIdAsync(UserId))
                .ReturnsAsync(before)
                .ReturnsAsync(after);
            harness.SetupProof(InvokeResult.Success);
            harness.SetupConsume();

            var result = await harness.RunAsync();

            Assert.That(result.PublicResult.Successful, Is.True);
            Assert.That(result.PublicResult.Result, Is.SameAs(after));
            Assert.That(result.PublicResult.Result.LastTotpAcceptedTimeStep, Is.EqualTo(42));
            Assert.That(before.LastTotpAcceptedTimeStep, Is.Zero);
            Assert.That(result.PublicResult.Result.TwoFactorEnabled, Is.EqualTo(!recovery));
            if (recovery)
            {
                Assert.That(result.PublicResult.Result.AuthenticatorKeySecretId, Is.Null);
                Assert.That(result.PublicResult.Result.RecoveryCodesSecretId, Is.EqualTo("rotated"));
            }
            harness.Users.Verify(repo => repo.FindByIdAsync(UserId), Times.Exactly(2));
            harness.Challenges.Verify(store => store.ConsumeAsync(ChallengeId), Times.Once);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task MissingPersistedUserAfterProofCannotEstablishSession(bool recovery)
        {
            var harness = new Harness(recovery);
            harness.Users.SetupSequence(repo => repo.FindByIdAsync(UserId))
                .ReturnsAsync(User())
                .ReturnsAsync((AppUser)null);
            harness.SetupProof(InvokeResult.Success);
            harness.SetupConsume();

            var result = await harness.RunAsync();

            Assert.That(result.PublicResult.Successful, Is.False);
            Assert.That(result.TransitionKey, Is.EqualTo(recovery ? RecoveryCodeAuthenticationFlowHandler.RejectedTransitionKey : TotpAuthenticationFlowHandler.RejectedTransitionKey));
            harness.Challenges.Verify(store => store.ConsumeAsync(ChallengeId), Times.Once);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task RejectedProofDoesNotConsumeChallengeOrReadBackUser(bool recovery)
        {
            var harness = new Harness(recovery);
            harness.Users.Setup(repo => repo.FindByIdAsync(UserId)).ReturnsAsync(User());
            harness.SetupProof(InvokeResult.FromError("invalid"));

            var result = await harness.RunAsync();

            Assert.That(result.PublicResult.Successful, Is.False);
            harness.Users.Verify(repo => repo.FindByIdAsync(UserId), Times.Once);
            harness.Challenges.Verify(store => store.ConsumeAsync(It.IsAny<string>()), Times.Never);
        }

        private static AppUser User() => new AppUser(Email, "fixture")
        {
            Id = UserId,
            UserName = Email,
            Email = Email,
            TwoFactorEnabled = true,
            AuthenticatorKeySecretId = "original",
            RecoveryCodesSecretId = "original-recovery"
        };

        private sealed class Harness
        {
            private readonly bool _recovery;
            private readonly Mock<IAppUserMfaManager> _mfa = new Mock<IAppUserMfaManager>(MockBehavior.Strict);
            private readonly Mock<IAppConfig> _config = new Mock<IAppConfig>();
            private readonly MfaChallenge _challenge = new MfaChallenge
            {
                Id = ChallengeId,
                UserId = UserId,
                Email = Email,
                AvailableProviders = new[] { "totp" }
            };

            internal Mock<IAppUserRepo> Users { get; } = new Mock<IAppUserRepo>(MockBehavior.Strict);
            internal Mock<IMfaChallengeStore> Challenges { get; } = new Mock<IMfaChallengeStore>(MockBehavior.Strict);

            internal Harness(bool recovery)
            {
                _recovery = recovery;
                _config.SetupGet(config => config.SystemOwnerOrg).Returns(EntityHeader.Create("DDDDDDDDDDDDDDDDDDDDDDDDDDDDDDDD", "System"));
                Challenges.Setup(store => store.GetAsync(ChallengeId)).ReturnsAsync(InvokeResult<MfaChallenge>.Create(_challenge));
            }

            internal void SetupProof(InvokeResult result)
            {
                if (_recovery)
                    _mfa.Setup(manager => manager.ConsumeRecoveryCodeAsync(UserId, "fixture-proof", true, It.IsAny<EntityHeader>(), It.IsAny<EntityHeader>())).ReturnsAsync(result);
                else
                    _mfa.Setup(manager => manager.VerifyTotpAsync(UserId, "fixture-proof", true, It.IsAny<EntityHeader>(), It.IsAny<EntityHeader>())).ReturnsAsync(result);
            }

            internal void SetupConsume() =>
                Challenges.Setup(store => store.ConsumeAsync(ChallengeId)).ReturnsAsync(InvokeResult<MfaChallenge>.Create(_challenge));

            internal Task<AuthenticationFlowResult<AppUser>> RunAsync() => _recovery
                ? new RecoveryCodeAuthenticationFlowHandler(Users.Object, _mfa.Object, _config.Object, Challenges.Object)
                    .HandleAsync(new RecoveryCodeSignInRequest { Email = Email, MfaChallengeId = ChallengeId, RecoveryCode = "fixture-proof" })
                : new TotpAuthenticationFlowHandler(Users.Object, _mfa.Object, _config.Object, Challenges.Object)
                    .HandleAsync(new TotpSignInRequest { Email = Email, MfaChallengeId = ChallengeId, Totp = "fixture-proof" });
        }
    }
}
