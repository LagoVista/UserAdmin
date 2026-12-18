using LagoVista.Core.Validation;
using System.Collections.Generic;
using System.Linq;

namespace LagoVista.UserAdmin.Models.Testing
{
    // Only stable status codes and fixed messages may cross the signed boundary.
    public static class AuthVerificationDiagnostics
    {
        private static readonly Dictionary<string, string> Messages = new Dictionary<string, string>
        {
            ["auth_lookup_user_not_found"] = "PasswordAuthUserNotFound was recorded during the run. The login did not reach password verification.",
            ["auth_lookup_login_missing"] = "The post-run sign-in lookup could not find the synthetic account.",
            ["auth_lookup_login_mismatch"] = "The post-run sign-in lookup resolved a different account. No additional logs were queried.",
            ["auth_lookup_login_error"] = "The post-run sign-in lookup threw an exception.",
            ["auth_lookup_login_anonymous"] = "The post-run lookup matched the synthetic account. Its current failure log destination is the anonymous partition.",
            ["auth_lookup_login_org"] = "The post-run lookup matched the synthetic account. Its current failure log destination is the admitted organization.",
            ["auth_lookup_login_other"] = "The post-run lookup matched the synthetic account. Its current failure log destination is outside the authorized partitions and was not queried.",
            ["auth_verification_invalid"] = "The verification request did not match the admitted scenario.",
            ["auth_verification_failed"] = "UserAdmin server verification failed.",
            ["auth_verification_transport_failed"] = "Forge could not complete the signed verification request.",
            ["auth_verification_view_failed"] = "The final view did not match the scenario.",
            ["auth_verification_snapshot_failed"] = "UserAdmin could not read the synthetic account state.",
            ["auth_verification_log_query_failed"] = "UserAdmin could not read the required authentication logs.",
            ["auth_verification_event_missing"] = "An expected authentication event was missing.",
            ["auth_verification_password_started_missing"] = "Missing authentication event: PasswordAuthenticationStarted.",
            ["auth_verification_password_failed_missing"] = "Missing authentication event: PasswordAuthenticationFailed.",
            ["auth_verification_browser_failed"] = "The submitted browser run did not pass.",
            ["auth_post_ensureuserexists"] = "Postcondition failed: EnsureUserExists.",
            ["auth_post_ensureuserdoesnotexist"] = "Postcondition failed: EnsureUserDoesNotExist.",
            ["auth_post_belongstoorg"] = "Postcondition failed: BelongsToOrg.",
            ["auth_post_emailconfirmed"] = "Postcondition failed: EmailConfirmed.",
            ["auth_post_userhasemail"] = "Postcondition failed: UserHasEmail.",
            ["auth_post_userhasfirstname"] = "Postcondition failed: UserHasFirstName.",
            ["auth_post_userhaslastname"] = "Postcondition failed: UserHasLastName.",
            ["auth_post_phonenumberconfirmed"] = "Postcondition failed: PhoneNumberConfirmed.",
            ["auth_post_twofactorenabled"] = "Postcondition failed: TwoFactorEnabled.",
            ["auth_post_isaccountdisabled"] = "Postcondition failed: IsAccountDisabled.",
            ["auth_post_islockedout"] = "Postcondition failed: IsLockedOut.",
            ["auth_post_haslastlogin"] = "Postcondition failed: HasLastLogin.",
            ["auth_post_isorgadmin"] = "Postcondition failed: IsOrgAdmin.",
            ["auth_post_haspassword"] = "Postcondition failed: HasPassword.",
            ["auth_post_isanonymous"] = "Postcondition failed: IsAnonymous.",
            ["auth_post_showwelcome"] = "Postcondition failed: ShowWelcome.",
            ["auth_post_accessfailedcount"] = "Postcondition failed: AccessFailedCount.",
            ["auth_post_lastmfadatetimeutc"] = "Postcondition failed: LastMfaDateTimeUtc.",
        };

        static AuthVerificationDiagnostics()
        {
            foreach (var scope in new[] { "org_id", "org_name", "anonymous_id", "anonymous_name" })
            {
                var label = (scope.StartsWith("org_") ? "Organization" : "Anonymous") +
                    (scope.EndsWith("_id") ? " partition by user ID" : " partition by username");
                var prefix = "auth_lookup_" + scope + "_";
                Messages[prefix + "empty"] = label + " returned no rows.";
                Messages[prefix + "outside"] = label + " returned rows only outside the run window.";
                Messages[prefix + "inside"] = label + " returned rows inside the run window.";
                Messages[prefix + "full"] = label + " reached the 100-row page limit.";
                Messages[prefix + "failed"] = label + " query failed.";
            }
            Messages["auth_lookup_exhausted"] = "Expected events still missing after five reads, 250 ms apart. Final lookup used a five-second margin on each side of the run.";
        }

        public static ErrorMessage Safe(string code)
        {
            if (code == null || !Messages.ContainsKey(code)) code = "auth_verification_failed";
            return new ErrorMessage(code, Messages[code]);
        }

        public static ErrorMessage[] Sanitize(IEnumerable<ErrorMessage> errors)
        {
            return (errors ?? Enumerable.Empty<ErrorMessage>()).Select(error => Safe(error?.ErrorCode))
                .GroupBy(error => error.ErrorCode).Select(group => group.First())
                .DefaultIfEmpty(Safe("auth_verification_failed")).ToArray();
        }
    }
}
