using System;

namespace LagoVista.UserAdmin.Models.Users
{
    /// <summary>
    /// Positive, server-observed choices made during direct AppTrex signup.
    /// Persist on the registered account, not on a short-lived browser or model transcript.
    /// </summary>
    public sealed class AppTrexRegistrationConsent
    {
        public const string CurrentAiTeamVersion = "apptrex-ai-team-1";
        public const string CurrentAiTeamText =
            "I understand that AppTrex Trexels are AI-powered virtual team members, not human employees.";

        public bool AiTeamAcknowledged { get; set; }
        public string AiTeamVersion { get; set; }
        public string AiTeamText { get; set; }
        public bool TermsAccepted { get; set; }
        public string TermsVersion { get; set; }
        public DateTime AcceptedUtc { get; set; }
        public string IpAddress { get; set; }
        public string OriginActorId { get; set; }
        public string OriginConversationId { get; set; }
        public string OriginJourney { get; set; }
        public string CustomerOrganizationId { get; set; }

        // Server assigned only for a deliberately reserved synthetic DEV registration.
        public string DevTestRunId { get; set; }
        public const string DevTestEmailDomain = "@apptrex.test";
        public const string DevTestEmailPrefix = "commissioning-";

        public static bool IsReservedDevEmail(string email)
            => email?.Trim().EndsWith(DevTestEmailDomain, StringComparison.OrdinalIgnoreCase) == true;

        public static bool TryGetDevTestRunId(string email, out string runId)
        {
            runId = null;
            if (!IsReservedDevEmail(email)) return false;
            var normalized = email.Trim().ToLowerInvariant();
            if (!normalized.StartsWith(DevTestEmailPrefix, StringComparison.Ordinal)) return false;
            var value = normalized.Substring(DevTestEmailPrefix.Length,
                normalized.Length - DevTestEmailPrefix.Length - DevTestEmailDomain.Length);
            if (!Guid.TryParseExact(value, "N", out var parsed) || parsed == Guid.Empty) return false;
            runId = parsed.ToString("N");
            return true;
        }

        public bool MatchesDevTestEmail(string email)
            => TryGetDevTestRunId(email, out var runId) &&
                String.Equals(DevTestRunId, runId, StringComparison.Ordinal);
    }
}
