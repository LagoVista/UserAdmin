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
    }
}
