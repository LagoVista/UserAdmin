using LagoVista.Core;
using LagoVista.Core.Models;
using LagoVista.Core.Models.UIMetaData;
using LagoVista.UserAdmin.Models.Security;
using LagoVista.UserAdmin.Models.Testing;
using LagoVista.UserAdmin.Models.Users;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace LagoVista.UserAdmin.Managers
{
    public partial class AppUserTestingManager
    {
        private static EntityHeader<SetCondition> ToCondition(bool value)
        {
            return EntityHeader<SetCondition>.Create(value ? SetCondition.Set : SetCondition.NotSet);
        }

        private static bool IsLockedOut(AppUser appUser)
        {
            if (appUser == null || !appUser.LockoutEnabled || String.IsNullOrWhiteSpace(appUser.LockoutDate)) return false;

            try
            {
                return appUser.LockoutDate.ToDateTime() > DateTime.UtcNow;
            }
            catch
            {
                return false;
            }
        }

        private async Task<AuthTenantStateSnapshot> BuildFinalSnapshotAsync()
        {
            var appUser = await _appUserRepo.FindByIdAsync(TestUserSeed.User.Id);
            if (appUser == null)
            {
                return new AuthTenantStateSnapshot
                {
                    EnsureUserExists = EntityHeader<SetCondition>.Create(SetCondition.NotSet),
                    EnsureUserDoesNotExist = EntityHeader<SetCondition>.Create(SetCondition.Set)
                };
            }

            return new AuthTenantStateSnapshot
            {
                EnsureUserExists = EntityHeader<SetCondition>.Create(SetCondition.Set),
                EnsureUserDoesNotExist = EntityHeader<SetCondition>.Create(SetCondition.NotSet),
                BelongsToOrg = ToCondition(appUser.Organizations != null && appUser.Organizations.Count > 0),
                EmailConfirmed = ToCondition(appUser.EmailConfirmed),
                UserHasEmail = ToCondition(!String.IsNullOrWhiteSpace(appUser.Email)),
                UserHasFirstName = ToCondition(!String.IsNullOrWhiteSpace(appUser.FirstName)),
                UserHasLastName = ToCondition(!String.IsNullOrWhiteSpace(appUser.LastName)),
                PhoneNumberConfirmed = ToCondition(appUser.PhoneNumberConfirmed),
                TwoFactorEnabled = ToCondition(appUser.TwoFactorEnabled),
                IsAccountDisabled = ToCondition(appUser.IsAccountDisabled),
                IsLockedOut = ToCondition(IsLockedOut(appUser)),
                AccessFailedCount = appUser.AccessFailedCount,
                HasLastLogin = ToCondition(!String.IsNullOrWhiteSpace(appUser.LastLogin)),
                IsOrgAdmin = ToCondition(appUser.IsOrgAdmin),
                HasPassword = ToCondition(!String.IsNullOrWhiteSpace(appUser.PasswordHash)),
                IsAnonymous = ToCondition(appUser.IsAnonymous),
                ShowWelcome = ToCondition(appUser.ShowWelcome),
                LastMfaDateTimeUtc = appUser.LastMfaDateTimeUtc
            };
        }

        private static void CompareCondition(string name, EntityHeader<SetCondition> expected, EntityHeader<SetCondition> actual, List<string> errors, List<string> codes)
        {
            if (expected == null || expected.Value == SetCondition.DontCare) return;
            if (actual != null && actual.Value == expected.Value) return;
            codes?.Add("auth_post_" + name.ToLowerInvariant());
            errors.Add($"Postcondition '{name}' expected '{expected.Value}' but observed '{actual?.Value.ToString() ?? "null"}'.");
        }

        private static void ComparePostConditions(AuthTenantStateSnapshot expected, AuthTenantStateSnapshot actual, List<string> errors, List<string> codes)
        {
            if (expected == null) return;

            CompareCondition(nameof(expected.EnsureUserExists), expected.EnsureUserExists, actual.EnsureUserExists, errors, codes);
            CompareCondition(nameof(expected.EnsureUserDoesNotExist), expected.EnsureUserDoesNotExist, actual.EnsureUserDoesNotExist, errors, codes);
            CompareCondition(nameof(expected.BelongsToOrg), expected.BelongsToOrg, actual.BelongsToOrg, errors, codes);
            CompareCondition(nameof(expected.EmailConfirmed), expected.EmailConfirmed, actual.EmailConfirmed, errors, codes);
            CompareCondition(nameof(expected.UserHasEmail), expected.UserHasEmail, actual.UserHasEmail, errors, codes);
            CompareCondition(nameof(expected.UserHasFirstName), expected.UserHasFirstName, actual.UserHasFirstName, errors, codes);
            CompareCondition(nameof(expected.UserHasLastName), expected.UserHasLastName, actual.UserHasLastName, errors, codes);
            CompareCondition(nameof(expected.PhoneNumberConfirmed), expected.PhoneNumberConfirmed, actual.PhoneNumberConfirmed, errors, codes);
            CompareCondition(nameof(expected.TwoFactorEnabled), expected.TwoFactorEnabled, actual.TwoFactorEnabled, errors, codes);
            CompareCondition(nameof(expected.IsAccountDisabled), expected.IsAccountDisabled, actual.IsAccountDisabled, errors, codes);
            CompareCondition(nameof(expected.IsLockedOut), expected.IsLockedOut, actual.IsLockedOut, errors, codes);
            CompareCondition(nameof(expected.HasLastLogin), expected.HasLastLogin, actual.HasLastLogin, errors, codes);
            CompareCondition(nameof(expected.IsOrgAdmin), expected.IsOrgAdmin, actual.IsOrgAdmin, errors, codes);
            CompareCondition(nameof(expected.HasPassword), expected.HasPassword, actual.HasPassword, errors, codes);
            CompareCondition(nameof(expected.IsAnonymous), expected.IsAnonymous, actual.IsAnonymous, errors, codes);
            CompareCondition(nameof(expected.ShowWelcome), expected.ShowWelcome, actual.ShowWelcome, errors, codes);

            if (expected.AccessFailedCount.HasValue && expected.AccessFailedCount.Value != actual.AccessFailedCount)
            {
                codes?.Add("auth_post_accessfailedcount");
                errors.Add($"Postcondition '{nameof(expected.AccessFailedCount)}' expected '{expected.AccessFailedCount.Value}' but observed '{actual.AccessFailedCount}'.");
            }

            if (!String.IsNullOrWhiteSpace(expected.LastMfaDateTimeUtc) && !String.Equals(expected.LastMfaDateTimeUtc, actual.LastMfaDateTimeUtc, StringComparison.Ordinal))
            {
                codes?.Add("auth_post_lastmfadatetimeutc");
                errors.Add($"Postcondition '{nameof(expected.LastMfaDateTimeUtc)}' did not match the observed value.");
            }
        }

        private static DateTime ParseRunTime(string value, DateTime fallback)
        {
            if (String.IsNullOrWhiteSpace(value)) return fallback;
            if (DateTime.TryParse(value, null, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed)) return parsed.ToUniversalTime();
            return fallback;
        }

        private async Task<List<string>> LoadObservedAuthEventsAsync(AppUserTestRun run, EntityHeader org, EntityHeader user, bool admittedForge, List<string> lookup)
        {
            var fromUtc = ParseRunTime(run.Started, DateTime.UtcNow.AddMinutes(-5)).AddSeconds(-5);
            var toUtc = ParseRunTime(run.Finished, DateTime.UtcNow).AddSeconds(5);
            var request = new ListRequest
            {
                PageSize = 100,
                StartDate = CalendarDate.Create(fromUtc.Year, fromUtc.Month, fromUtc.Day),
                EndDate = CalendarDate.Create(toUtc.Year, toUtc.Month, toUtc.Day)
            };

            var partitions = new List<EntityHeader> { org };
            // Password attempts begin before an organization has been established.
            // Only admitted DEV runs can inspect the fixed fixture in that partition.
            if (admittedForge) partitions.Add(EntityHeader.Create("anonymous", "Anonymous"));

            var logs = new List<AuthenticationLog>();
            foreach (var partition in partitions)
            {
                var prefix = partition == org ? "auth_lookup_org_" : "auth_lookup_anonymous_";
                await ReadAsync(prefix + "id_", () => _authLogMgr.GetForUserIdAsync(TestUserSeed.User.Id, request, partition, user));
                await ReadAsync(prefix + "name_", () => _authLogMgr.GetForUserNameAsync(TestUserSeed.Email.ToLowerInvariant(), request, partition, user));
            }

            async Task ReadAsync(string prefix, Func<Task<ListResponse<AuthenticationLog>>> read)
            {
                try
                {
                    var response = await read();
                    if (!response.Successful) throw new InvalidOperationException("Synthetic authentication log query failed.");
                    var rows = (response.Model ?? Enumerable.Empty<AuthenticationLog>()).ToList();
                    logs.AddRange(rows);
                    lookup?.Add(prefix + (rows.Count == 0 ? "empty" :
                        rows.Any(log => log.CreationDate >= fromUtc && log.CreationDate <= toUtc) ? "inside" : "outside"));
                    if (rows.Count >= 100) lookup?.Add(prefix + "full");
                }
                catch (Exception ex) when (lookup != null && !(ex is OperationCanceledException))
                {
                    lookup.Add(prefix + "failed");
                    throw;
                }
            }

            return logs
                .Where(log => log.CreationDate >= fromUtc && log.CreationDate <= toUtc)
                .Select(log => log.AuthType)
                .Where(authType => !String.IsNullOrWhiteSpace(authType))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private async Task<AuthLogReviewSummary> ReviewAuthLogsAsync(AppUserTestRun run, AppUserTestScenario scenario, EntityHeader org, EntityHeader user, List<string> lookup)
        {
            var expected = scenario.ExpectedAuthLogEvents ?? new List<string>();
            var review = new AuthLogReviewSummary
            {
                FromUtc = ParseRunTime(run.Started, DateTime.UtcNow.AddMinutes(-5)).ToString("O"),
                ToUtc = ParseRunTime(run.Finished, DateTime.UtcNow).ToString("O")
            };

            for (var attempt = 0; attempt < 5; attempt++)
            {
                lookup?.Clear();
                review.ObservedEvents = await LoadObservedAuthEventsAsync(run, org, user, lookup != null, lookup);
                review.ExpectedEventsMissing = expected.Where(item => !review.ObservedEvents.Contains(item, StringComparer.OrdinalIgnoreCase)).ToList();
                if (review.ExpectedEventsMissing.Count == 0 || attempt == 4) break;
                await Task.Delay(250);
            }

            return review;
        }

        // Repeat the sign-in manager's lookup only for an admitted DEV fixture.
        // This describes current routing, not proof that a log was written.
        private async Task<string> DescribePasswordLookupAsync(EntityHeader org)
        {
            try
            {
                var account = await _userManager.FindByNameAsync(TestUserSeed.Email);
                if (account == null) return "auth_lookup_login_missing";
                if (account.Id != TestUserSeed.User.Id) return "auth_lookup_login_mismatch";

                var destination = account.CurrentOrganization?.Id.Value;
                if (String.IsNullOrWhiteSpace(destination) || destination == "?" || destination == "anonymous")
                    return "auth_lookup_login_anonymous";

                return destination == org.Id ? "auth_lookup_login_org" : "auth_lookup_login_other";
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                return "auth_lookup_login_error";
            }
        }

        private async Task VerifyCompletedRunAsync(AppUserTestRun run, AppUserTestScenario scenario, EntityHeader org, EntityHeader user, List<string> codes = null)
        {
            run.Verification ??= new TestRunVerification();
            run.Verification.Errors ??= new List<string>();
            run.Verification.Warnings ??= new List<string>();

            if (scenario.ExpectedView != null && !String.IsNullOrWhiteSpace(scenario.ExpectedView.Id))
            {
                var expectedViewId = scenario.ExpectedView.Id;
                if (!expectedViewId.StartsWith("app.", StringComparison.OrdinalIgnoreCase))
                {
                    var expectedView = await _authViewRepo.GetByIdAsync(expectedViewId);
                    if (expectedView != null)
                        expectedViewId = expectedView.ViewId;
                }

                if (!String.Equals(expectedViewId, run.FinalViewId, StringComparison.OrdinalIgnoreCase))
                {
                    codes?.Add("auth_verification_view_failed");
                        run.Verification.Errors.Add($"Expected final view '{expectedViewId}' but runner observed '{run.FinalViewId ?? "null"}'.");
                }
            }

            try
            {
                run.Verification.FinalSnapshot = await BuildFinalSnapshotAsync();
                ComparePostConditions(scenario.PostConditions, run.Verification.FinalSnapshot, run.Verification.Errors, codes);
            }
            catch (Exception ex) when (codes != null && !(ex is OperationCanceledException))
            {
                _adminLogger.Trace($"Synthetic snapshot failed: {ex.GetType().Name}.");
                codes.Add("auth_verification_snapshot_failed");
                run.Verification.Errors.Add("Synthetic snapshot failed.");
            }

            var lookup = codes == null ? null : new List<string>();
            try
            {
                run.Verification.AuthLogReview = await ReviewAuthLogsAsync(run, scenario, org, user, lookup);
                foreach (var missingEvent in run.Verification.AuthLogReview.ExpectedEventsMissing)
                {
                    codes?.Add(missingEvent == "PasswordAuthenticationStarted" ? "auth_verification_password_started_missing" :
                        missingEvent == "PasswordAuthenticationFailed" ? "auth_verification_password_failed_missing" : "auth_verification_event_missing");
                    run.Verification.Errors.Add($"Expected auth log event '{missingEvent}' was not observed during the run.");
                }
                if (codes != null && run.Verification.AuthLogReview.ExpectedEventsMissing.Any())
                {
                    codes.Add("auth_lookup_exhausted");
                    codes.AddRange(lookup);
                    var review = run.Verification.AuthLogReview;
                    if (review.ExpectedEventsMissing.Contains(nameof(AuthLogTypes.PasswordAuthenticationFailed), StringComparer.OrdinalIgnoreCase))
                    {
                        if (review.ObservedEvents.Contains(nameof(AuthLogTypes.PasswordAuthUserNotFound), StringComparer.OrdinalIgnoreCase))
                            codes.Add("auth_lookup_user_not_found");
                        codes.Add(await DescribePasswordLookupAsync(org));
                    }
                }
            }
            catch (Exception ex) when (codes != null && !(ex is OperationCanceledException))
            {
                _adminLogger.Trace($"Synthetic authentication log query failed: {ex.GetType().Name}.");
                codes.Add("auth_verification_log_query_failed");
                codes.AddRange(lookup);
                run.Verification.Errors.Add("Synthetic authentication log query failed.");
            }

            if (run.Verification.Errors.Count > 0)
            {
                run.Status = TestRunStatus.Failed;
                run.ErrorMessage = String.Join(" | ", run.Verification.Errors);
            }
        }
    }
}
