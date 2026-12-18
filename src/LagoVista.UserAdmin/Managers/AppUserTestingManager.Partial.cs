using LagoVista.Core.Models;
using LagoVista.Core.Validation;
using LagoVista.UserAdmin.Models.Testing;
using System.Collections.Generic;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace LagoVista.UserAdmin.Managers
{
    public partial class AppUserTestingManager
    {
        public Task<InvokeResult<AuthRunnerPlan>> BuildRunnerPlanAsync(string scenarioId, bool headless, EntityHeader org, EntityHeader user)
            => BuildPlanAsync(scenarioId, headless, org, user, false);

        // Called only after the signed controller admits the active machine-owned execution.
        public Task<InvokeResult<AuthRunnerPlan>> BuildAdmittedForgePlanAsync(string scenarioId, EntityHeader org, LagoVista.Core.Interfaces.ISystemUsers systemUsers)
        {
            var actor = systemUsers?.HostUser;
            if (AppConfig?.Environment != LagoVista.Core.Interfaces.Environments.Development ||
                String.IsNullOrWhiteSpace(org?.Id) || !String.Equals(org.Id, AppConfig.SystemOwnerOrg?.Id, StringComparison.OrdinalIgnoreCase) ||
                String.IsNullOrWhiteSpace(actor?.Id))
                return Task.FromResult(InvokeResult<AuthRunnerPlan>.FromError("DEV fixture authority required.", "auth_plan_seed_authorization_failed"));

            return BuildPlanAsync(scenarioId, true, org, actor, true);
        }

        private async Task<InvokeResult<AuthRunnerPlan>> BuildPlanAsync(string scenarioId, bool headless, EntityHeader org, EntityHeader user, bool admittedForge)
        {
            var stage = "auth_plan_definition_invalid";
            try
            {
                var result = await BuildRunnerPlanCoreAsync(scenarioId, headless, org, user, value => stage = value, admittedForge);
                if (headless && !result.Successful)
                {
                    _adminLogger.Trace($"Headless auth preparation rejected at {stage}.");
                    return InvokeResult<AuthRunnerPlan>.FromError("UserAdmin preparation stage rejected the scenario.", stage);
                }

                return result;
            }
            catch (Exception ex) when (headless && !(ex is OperationCanceledException))
            {
                _adminLogger.Trace($"Headless auth preparation failed at {stage}; exception type {ex.GetType().Name}.");
                return InvokeResult<AuthRunnerPlan>.FromError("UserAdmin preparation stage failed.", stage);
            }
        }

        private async Task<InvokeResult<AuthRunnerPlan>> BuildRunnerPlanCoreAsync(string scenarioId, bool headless, EntityHeader org, EntityHeader user, Action<string> reportStage, bool admittedForge)
        {
            if (String.IsNullOrEmpty(scenarioId)) return InvokeResult<AuthRunnerPlan>.FromError("MissingScenarioId", "scenarioId is required.");

            reportStage("auth_plan_catalog_failed");
            var scenario = await _testScenarioRepo.GetByIdAsync(scenarioId);
            if (scenario == null) return InvokeResult<AuthRunnerPlan>.FromError("ScenarioNotFound", $"Scenario '{scenarioId}' not found.");

            reportStage("auth_plan_scenario_authorization_failed");
            await AuthorizeOrgAccessAsync(user, org, typeof(AppUserTestScenario), Actions.Read);
            reportStage("auth_plan_definition_invalid");

            if (scenario.AuthView == null || String.IsNullOrEmpty(scenario.AuthView.Id))
                return InvokeResult<AuthRunnerPlan>.FromError("MissingAuthView", "Scenario.AuthView is required.");

            reportStage("auth_plan_view_catalog_failed");
            var authView = await _authViewRepo.GetByIdAsync(scenario.AuthView.Id);
            if (authView == null) return InvokeResult<AuthRunnerPlan>.FromError("AuthViewNotFound", $"AuthView '{scenario.AuthView.Id}' not found.");

            var expectedCanonicalViewId = scenario.ExpectedView?.Text?.StartsWith("app.", StringComparison.OrdinalIgnoreCase) == true ? scenario.ExpectedView.Text : null;
            AuthView expectedView = null;
            if (String.IsNullOrWhiteSpace(expectedCanonicalViewId) && !String.IsNullOrWhiteSpace(scenario.ExpectedView?.Id))
            {
                expectedView = await _authViewRepo.GetByIdAsync(scenario.ExpectedView.Id);
                expectedCanonicalViewId = expectedView?.ViewId;
            }

            reportStage("auth_plan_definition_invalid");
            var selectedAction = ResolveAction(authView, scenario.ActionId, scenario.ActionFinder, scenario.Action);
            var actionFinder = selectedAction?.Finder ?? ToTestIdFinder(scenario.ActionFinder ?? scenario.Action?.Text);

            if (String.IsNullOrEmpty(authView.WebRoute ?? authView.Route)) return InvokeResult<AuthRunnerPlan>.FromError("MissingRoute", "AuthView web route is required.");
            if (String.IsNullOrEmpty(authView.RouteId)) return InvokeResult<AuthRunnerPlan>.FromError("MissingRouteId", "AuthView.RouteId is required.");
            if (String.IsNullOrEmpty(authView.ViewId)) return InvokeResult<AuthRunnerPlan>.FromError("MissingViewId", "AuthView.ViewId is required.");
            if (String.IsNullOrEmpty(actionFinder)) return InvokeResult<AuthRunnerPlan>.FromError("MissingActionFinder", $"Scenario action '{scenario.ActionId ?? scenario.Action?.Text ?? scenario.Action?.Id ?? "(null)"}' does not provide a usable finder.");

            var inputs = scenario.Inputs?.ToList() ?? new List<AppUserTestSettingsValue>();
            // Previously imported rejection scenarios assumed a remembered email.
            // Supply it locally for the isolated browser until the catalog is refreshed.
            if (admittedForge && String.Equals(scenarioId, "213F2A0A8D7462860F23214AD0EF8B8A", StringComparison.OrdinalIgnoreCase) &&
                authView.ViewId == "auth.continue.email.password" && inputs.Count == 1 &&
                inputs[0].Value == "user.invalid-password")
            {
                var email = authView.Fields?.FirstOrDefault(field =>
                    field.Finder == ToTestIdFinder("field:email") || field.Finder == "[data-testid='field:email']");
                inputs.Insert(0, new AppUserTestSettingsValue
                {
                    Name = "Email", Finder = email?.Finder ?? ToTestIdFinder("field:email"),
                    ValueType = "string", Required = true, Value = "user.email"
                });
            }

            foreach (var input in inputs)
            {
                if (String.IsNullOrEmpty(input.Finder)) return InvokeResult<AuthRunnerPlan>.FromError("MissingInputFinder", $"Input '{input.Name}' is missing Finder.");

                var matches = (authView.Fields ?? new List<AuthViewField>()).Where(field => String.Equals(field.Finder, input.Finder, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count == 0) return InvokeResult<AuthRunnerPlan>.FromError("InputFinderNotFound", $"Input finder '{input.Finder}' does not match a control on starting AuthView '{authView.ViewId}'.");
                if (matches.Count > 1) return InvokeResult<AuthRunnerPlan>.FromError("InputFinderAmbiguous", $"Input finder '{input.Finder}' matches {matches.Count} controls on starting AuthView '{authView.ViewId}'. Exactly one match is required.");

                var matchedField = matches[0];
                if (String.Equals(matchedField.FieldType, "checkbox", StringComparison.OrdinalIgnoreCase) && !String.Equals(input.ValueType, "boolean", StringComparison.OrdinalIgnoreCase))
                    return InvokeResult<AuthRunnerPlan>.FromError("InputValueTypeMismatch", $"Input finder '{input.Finder}' targets a checkbox and must use valueType 'boolean'.");
                if (String.Equals(input.ValueType, "boolean", StringComparison.OrdinalIgnoreCase) && !String.Equals(matchedField.FieldType, "checkbox", StringComparison.OrdinalIgnoreCase))
                    return InvokeResult<AuthRunnerPlan>.FromError("InputValueTypeMismatch", $"Input finder '{input.Finder}' uses valueType 'boolean', but matched control type is '{matchedField.FieldType}'.");
            }

            // State setup is a server responsibility. Do it before constructing inputs so every
            // symbolic canonical value can be converted into a concrete value for the runner.
            var credentialsResult = await ApplySetupAsync(scenarioId, org, user, reportStage, admittedForge, scenario);
            if (!credentialsResult.Successful) return credentialsResult.ToInvokeResult<AuthRunnerPlan>();
            var credentials = credentialsResult.Result ?? new TestUserCredentials();

            reportStage("auth_plan_totp_setup_failed");
            var totpSetupResult = await ApplyTotpSetupAsync(scenario, credentials, org, user);
            if (!totpSetupResult.Successful) return totpSetupResult.ToInvokeResult<AuthRunnerPlan>();

            reportStage("auth_plan_projection_failed");
            // The canonical test identity remains useful even for scenarios that deliberately
            // remove or omit the user record. Do not make the UI runner infer it locally.
            if (String.IsNullOrWhiteSpace(credentials.EmailAddress)) credentials.EmailAddress = TestUserSeed.Email;
            if (String.IsNullOrWhiteSpace(credentials.InvalidPassword) && !String.IsNullOrWhiteSpace(credentials.Password)) credentials.InvalidPassword = credentials.Password + "XYZ";

            var preparedInputs = new List<AuthRunnerInput>();
            foreach (var input in inputs)
            {
                var preparedValue = ResolvePreparedInputValue(input.Value, credentials);
                if (!String.IsNullOrWhiteSpace(preparedValue) && preparedValue.IndexOf("user.", StringComparison.OrdinalIgnoreCase) >= 0)
                    return InvokeResult<AuthRunnerPlan>.FromError("UnresolvedInputValue", $"Input '{input.Name}' contains unresolved symbolic value '{preparedValue}'.");

                var matchedField = authView.Fields.First(field => String.Equals(field.Finder, input.Finder, StringComparison.OrdinalIgnoreCase));
                preparedInputs.Add(new AuthRunnerInput
                {
                    Name = input.Name,
                    Finder = input.Finder,
                    Value = preparedValue,
                    ValueType = input.ValueType,
                    Required = matchedField.Required ?? input.Required,
                    Kind = matchedField.FieldType
                });
            }

            var start = new AuthRunnerViewTarget
            {
                ViewId = authView.ViewId,
                WebRoute = NormalizeRoute(authView.WebRoute ?? authView.Route),
                MobileRoute = authView.MobileRoute
            };

            var expected = new AuthRunnerViewTarget
            {
                ViewId = expectedView?.ViewId ?? expectedCanonicalViewId,
                WebRoute = expectedView == null ? null : NormalizeRoute(expectedView.WebRoute ?? expectedView.Route),
                MobileRoute = expectedView?.MobileRoute
            };

            var plan = new AuthRunnerPlan
            {
                RunId = Guid.NewGuid().ToString("N"),
                Scenario = scenario.ToEntityHeader(),
                ScenarioCanonicalKey = scenario.CanonicalKey,
                ScenarioName = scenario.Name,
                ScenarioDefinitionVersion = scenario.DefinitionVersion,
                ScenarioDefinitionHash = scenario.DefinitionHash,
                Start = start,
                Expected = expected,
                StartRoute = start.WebRoute,
                StartViewId = start.ViewId,
                Inputs = preparedInputs,
                Action = new AuthRunnerAction
                {
                    Id = selectedAction?.ActionId ?? scenario.ActionId,
                    Name = selectedAction?.Name ?? scenario.ActionId ?? scenario.Action?.Id,
                    Finder = actionFinder,
                    ActionType = selectedAction?.ActionType
                },
                Observations = new AuthRunnerObservations
                {
                    ExpectedEndViewId = expected.ViewId,
                    ExpectedEndRoute = expected.WebRoute,
                    ExpectedVisibleFinders = (scenario.ExpectedVisibleFinders ?? new List<string>()).Select(ToTestIdFinder).ToList(),
                    BusyStateFinder = "[data-testid=\"state:busy\"]"
                },
                Options = new AuthRunnerOptions
                {
                    Headless = headless,
                    SlowMoMs = headless ? 0 : 50,
                    TimeoutMs = 30000,
                    EnableTracing = false
                },
                UserCredentials = credentials
            };

            return InvokeResult<AuthRunnerPlan>.Create(plan);
        }

        private static string ResolvePreparedInputValue(string value, TestUserCredentials credentials)
        {
            if (String.IsNullOrEmpty(value)) return value;

            var result = value;
            result = ReplaceToken(result, "user.email", credentials?.EmailAddress);
            result = ReplaceToken(result, "user.invalid-password", credentials?.InvalidPassword);
            result = ReplaceToken(result, "user.password", credentials?.Password);
            result = ReplaceToken(result, "user.password-recovery-code", credentials?.PasswordRecoveryCode);
            result = ReplaceToken(result, "user.email-verification-code", credentials?.EmailVerificationCode);
            result = ReplaceToken(result, "user.password-reset-token", credentials?.PasswordResetToken);
            result = ReplaceToken(result, "user.email-confirmation-token", credentials?.EmailConfirmationToken);
            result = ReplaceToken(result, "user.magic-link-token", credentials?.MagicLinkToken);
            result = ReplaceToken(result, "user.prelogin-link", credentials?.PreloginLink);
            result = ReplaceToken(result, "user.passkey-credentials-id", credentials?.PasskeyCredentialsId);
            result = ReplaceToken(result, "user.user-id", credentials?.UserId);
            result = ReplaceToken(result, "user.invite-id", credentials?.InviteId);
            return result;
        }

        private static string ReplaceToken(string value, string token, string replacement)
        {
            if (String.IsNullOrEmpty(value) || String.IsNullOrEmpty(replacement) || value.IndexOf(token, StringComparison.OrdinalIgnoreCase) < 0) return value;
            var index = value.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            while (index >= 0)
            {
                value = value.Substring(0, index) + replacement + value.Substring(index + token.Length);
                index = value.IndexOf(token, index + replacement.Length, StringComparison.OrdinalIgnoreCase);
            }
            return value;
        }

        private static AuthFieldAction ResolveAction(AuthView view, string actionId, string actionFinder, EntityHeader legacyScenarioAction)
        {
            if (view?.Actions == null) return null;

            if (!String.IsNullOrWhiteSpace(actionId))
            {
                var byCanonicalId = view.Actions.FirstOrDefault(action => String.Equals(action.ActionId, actionId, StringComparison.OrdinalIgnoreCase));
                if (byCanonicalId != null) return byCanonicalId;
            }

            if (!String.IsNullOrWhiteSpace(actionFinder))
            {
                var byCanonicalFinder = view.Actions.FirstOrDefault(action => String.Equals(action.Finder, ToTestIdFinder(actionFinder), StringComparison.OrdinalIgnoreCase));
                if (byCanonicalFinder != null) return byCanonicalFinder;
            }

            if (legacyScenarioAction == null) return null;

            var byId = view.Actions.FirstOrDefault(action => String.Equals(action.Id, legacyScenarioAction.Id, StringComparison.OrdinalIgnoreCase));
            if (byId != null) return byId;

            var token = (legacyScenarioAction.Text ?? legacyScenarioAction.Id ?? String.Empty).Trim();
            if (String.IsNullOrEmpty(token)) return null;

            var finder = ToTestIdFinder(token);
            var byFinder = view.Actions.FirstOrDefault(action => String.Equals(action.Finder, finder, StringComparison.OrdinalIgnoreCase));
            if (byFinder != null) return byFinder;

            return view.Actions.FirstOrDefault(action => String.Equals(action.Name, token, StringComparison.OrdinalIgnoreCase));
        }

        private static string ToTestIdFinder(string finder)
        {
            if (String.IsNullOrWhiteSpace(finder) || finder.StartsWith("[", StringComparison.Ordinal)) return finder;
            return $"[data-testid=\"{finder}\"]";
        }

        private static string NormalizeRoute(string route)
        {
            if (String.IsNullOrEmpty(route)) return route;
            route = route.Trim();
            if (route.StartsWith("/")) route = route.Substring(1);
            return route;
        }
    }
}
