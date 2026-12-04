using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Tests;

/// <summary>
/// LT2: static guard over every lead controller (reflection, no host). Every action must carry a permission; every state-changing action
/// must be antiforgery protected and must require a specific (non view-only) permission; public capture is anonymous only with
/// antiforgery + rate limit + honeypot.
/// </summary>
public class LT2ControllerGuardTests
{
    private static readonly Assembly Web = typeof(Program).Assembly;

    private static readonly string[] ViewKeys = { Permissions.Leads.ViewOwn, Permissions.Leads.ViewTeam, Permissions.Leads.ViewAll };

    /// <summary>Allowed permission keys per lead controller (union of class and action attributes must stay inside this set).</summary>
    private static readonly Dictionary<string, string[]> Allowed = new()
    {
        ["LeadsController"] = ViewKeys.Concat(new[] { Permissions.Leads.Edit, Permissions.Leads.Delete, Permissions.Leads.Privacy }).ToArray(),
        ["LeadBoardController"] = ViewKeys.Concat(new[] { Permissions.Leads.Edit }).ToArray(),
        ["LeadTasksController"] = ViewKeys.Concat(new[] { Permissions.Leads.Edit }).ToArray(),
        ["LeadAssignController"] = new[] { Permissions.Leads.Assign },
        ["LeadMergeController"] = new[] { Permissions.Leads.Merge },
        ["LeadImportController"] = new[] { Permissions.Leads.Import, Permissions.Leads.Export },
        ["LeadReportsController"] = new[] { Permissions.Leads.Reports },
        ["LeadConversionController"] = new[] { Permissions.Leads.Convert },
        ["LeadCommunicationController"] = new[] { Permissions.Leads.Edit },
        ["LeadScoreController"] = new[] { Permissions.Leads.Edit },
        ["LeadQuickAddController"] = new[] { Permissions.Leads.Create },
        ["LeadSettingsController"] = new[] { Permissions.Leads.Settings },
        ["LeadStagesController"] = new[] { Permissions.Leads.Settings },
        ["LeadSourcesController"] = new[] { Permissions.Leads.Settings },
        ["LeadLostReasonsController"] = new[] { Permissions.Leads.Settings },
        ["LeadTagsController"] = new[] { Permissions.Leads.Settings },
        ["LeadTeamsController"] = new[] { Permissions.Leads.Settings },
        ["LeadCaptureSettingsController"] = new[] { Permissions.Leads.Settings },
        ["LeadSlaSettingsController"] = new[] { Permissions.Leads.Settings },
        ["LeadAssignmentRulesController"] = new[] { Permissions.Leads.Settings, Permissions.Leads.Assign },
        ["LeadScoringRulesController"] = new[] { Permissions.Leads.Settings },
        ["AiAssistController"] = new[] { Permissions.Ai.Use },
        ["AiSettingsController"] = new[] { Permissions.Ai.Settings }
    };

    /// <summary>POST actions that are per-user preferences and only need to see leads (saved list filters).</summary>
    private static readonly HashSet<string> ViewOnlyPosts = new() { "LeadsController.SaveView", "LeadsController.DeleteView" };

    private static IEnumerable<Type> LeadControllers() =>
        Web.GetTypes().Where(t => t.IsClass && !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t)
                                  && Allowed.ContainsKey(t.Name));

    private static IEnumerable<MethodInfo> Actions(Type controller) =>
        controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName && m.GetCustomAttribute<NonActionAttribute>() == null && ReturnsAction(m.ReturnType));

    private static bool ReturnsAction(Type t)
    {
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Task<>)) t = t.GetGenericArguments()[0];
        return typeof(IActionResult).IsAssignableFrom(t) || typeof(ActionResult).IsAssignableFrom(t);
    }

    private static List<HasPermissionAttribute> Perms(MethodInfo m) =>
        m.GetCustomAttributes<HasPermissionAttribute>(true)
            .Concat(m.DeclaringType!.GetCustomAttributes<HasPermissionAttribute>(true)).Distinct().ToList();

    private static bool IsPost(MethodInfo m) => m.GetCustomAttributes<HttpPostAttribute>(true).Any();

    private static bool HasAntiforgery(MethodInfo m) =>
        m.GetCustomAttributes<ValidateAntiForgeryTokenAttribute>(true).Any()
        || m.DeclaringType!.GetCustomAttributes<ValidateAntiForgeryTokenAttribute>(true).Any();

    private static string Name(MethodInfo m) => m.DeclaringType!.Name + "." + m.Name;

    [Fact]
    public void All_expected_lead_controllers_exist()
    {
        var found = LeadControllers().Select(t => t.Name).ToHashSet();
        foreach (var name in Allowed.Keys) Assert.Contains(name, found);
    }

    [Fact]
    public void Every_lead_action_has_a_known_permission_and_stays_inside_its_controller_set()
    {
        foreach (var controller in LeadControllers())
        {
            var actions = Actions(controller).ToList();
            Assert.NotEmpty(actions);
            foreach (var action in actions)
            {
                Assert.False(action.GetCustomAttributes<AllowAnonymousAttribute>(true).Any()
                             || controller.GetCustomAttributes<AllowAnonymousAttribute>(true).Any(), Name(action) + " is anonymous");

                var perms = Perms(action);
                Assert.True(perms.Count > 0, Name(action) + " has no [HasPermission]");
                foreach (var key in perms.SelectMany(p => p.Permissions))
                {
                    Assert.True(Permissions.IsKnown(key), Name(action) + " uses unknown permission " + key);
                    Assert.True(Allowed[controller.Name].Contains(key), Name(action) + " uses unexpected permission " + key);
                }
            }
        }
    }

    [Fact]
    public void Every_state_changing_lead_action_is_antiforgery_protected_and_needs_more_than_view()
    {
        foreach (var controller in LeadControllers())
        {
            foreach (var action in Actions(controller).Where(IsPost))
            {
                Assert.True(HasAntiforgery(action), Name(action) + " is a POST without [ValidateAntiForgeryToken]");
                if (ViewOnlyPosts.Contains(Name(action))) continue;
                var keys = Perms(action).Select(p => p.Permissions).ToList();
                Assert.True(keys.Any(any => any.Any(k => !ViewKeys.Contains(k))),
                    Name(action) + " changes data but only requires a view permission");
            }
        }
    }

    [Fact]
    public void Get_actions_never_change_state_by_name()
    {
        var risky = new[] { "Delete", "Merge", "Unmerge", "Anonymize", "Assign", "AutoAssign", "Bulk", "Move", "Convert", "Complete", "Cancel", "SetManual", "Recompute" };
        foreach (var controller in LeadControllers())
        {
            foreach (var action in Actions(controller).Where(a => !IsPost(a)))
            {
                // an action without any verb attribute answers GET too: it must not be one of the state-changing names
                var isGetOnly = action.GetCustomAttributes<HttpGetAttribute>(true).Any();
                Assert.True(isGetOnly || !risky.Contains(action.Name), Name(action) + " has no HTTP verb but looks state changing");
            }
        }
    }

    [Theory]
    [InlineData("LeadsController", "Delete", Permissions.Leads.Delete)]
    [InlineData("LeadsController", "Anonymize", Permissions.Leads.Privacy)]
    [InlineData("LeadsController", "Edit", Permissions.Leads.Edit)]
    [InlineData("LeadsController", "ChangeStage", Permissions.Leads.Edit)]
    [InlineData("LeadsController", "Bulk", Permissions.Leads.Edit)]
    [InlineData("LeadsController", "UploadDocument", Permissions.Leads.Edit)]
    [InlineData("LeadImportController", "Export", Permissions.Leads.Export)]
    [InlineData("LeadImportController", "Import", Permissions.Leads.Import)]
    [InlineData("LeadImportController", "Preview", Permissions.Leads.Import)]
    [InlineData("LeadAssignController", "Assign", Permissions.Leads.Assign)]
    [InlineData("LeadAssignController", "AutoAssign", Permissions.Leads.Assign)]
    [InlineData("LeadMergeController", "Merge", Permissions.Leads.Merge)]
    [InlineData("LeadMergeController", "Unmerge", Permissions.Leads.Merge)]
    [InlineData("LeadConversionController", "Booking", Permissions.Leads.Convert)]
    [InlineData("LeadConversionController", "Lease", Permissions.Leads.Convert)]
    [InlineData("LeadConversionController", "ServiceRequest", Permissions.Leads.Convert)]
    [InlineData("LeadReportsController", "Index", Permissions.Leads.Reports)]
    [InlineData("LeadQuickAddController", "Create", Permissions.Leads.Create)]
    [InlineData("LeadScoreController", "SetManual", Permissions.Leads.Edit)]
    [InlineData("LeadCommunicationController", "SendEmail", Permissions.Leads.Edit)]
    [InlineData("AiAssistController", "Summary", Permissions.Ai.Use)]
    [InlineData("AiAssistController", "SuggestReply", Permissions.Ai.Use)]
    [InlineData("AiAssistController", "Extract", Permissions.Ai.Use)]
    [InlineData("AiSettingsController", "Save", Permissions.Ai.Settings)]
    [InlineData("AiSettingsController", "TestConnection", Permissions.Ai.Settings)]
    public void Sensitive_actions_demand_exactly_their_own_permission(string controller, string action, string expected)
    {
        var type = LeadControllers().Single(t => t.Name == controller);
        var methods = Actions(type).Where(a => a.Name == action).ToList();
        Assert.NotEmpty(methods);
        foreach (var method in methods)
        {
            var anyOf = Perms(method).Select(p => p.Permissions).ToList();
            Assert.True(anyOf.Any(set => set.Contains(expected)), Name(method) + " must require " + expected);
        }
    }

    [Fact]
    public void Ai_settings_and_ai_use_are_separate_permissions_on_separate_controllers()
    {
        var assist = LeadControllers().Single(t => t.Name == "AiAssistController");
        var settings = LeadControllers().Single(t => t.Name == "AiSettingsController");
        Assert.DoesNotContain(Permissions.Ai.Settings, Actions(assist).SelectMany(a => Perms(a).SelectMany(p => p.Permissions)));
        Assert.DoesNotContain(Permissions.Ai.Use, Actions(settings).SelectMany(a => Perms(a).SelectMany(p => p.Permissions)));
    }

    [Fact]
    public void Ai_endpoints_are_post_only_with_antiforgery_and_a_request_size_limit()
    {
        var assist = LeadControllers().Single(t => t.Name == "AiAssistController");
        foreach (var action in Actions(assist))
        {
            Assert.True(IsPost(action), Name(action) + " must be POST (suggestions are never a GET link)");
            Assert.True(HasAntiforgery(action), Name(action) + " needs antiforgery");
            Assert.True(action.GetCustomAttributes<RequestSizeLimitAttribute>(true).Any(), Name(action) + " needs [RequestSizeLimit]");
        }
    }

    // ------------------------------------------------------------------------------------------ public capture

    [Fact]
    public void Public_capture_is_anonymous_only_with_antiforgery_rate_limit_and_a_honeypot()
    {
        var type = Web.GetTypes().Single(t => t.Name == "LeadCaptureController");
        Assert.True(type.GetCustomAttributes<AllowAnonymousAttribute>(true).Any());

        var posts = Actions(type).Where(IsPost).ToList();
        Assert.True(posts.Count >= 6, "property, project, contact, service, booking-start and newsletter forms");
        foreach (var post in posts)
        {
            Assert.True(HasAntiforgery(post), Name(post) + " needs antiforgery");
            Assert.True(post.GetCustomAttributes<EnableRateLimitingAttribute>(true).Any(), Name(post) + " needs a rate limit policy");
            var form = post.GetParameters().First().ParameterType;
            Assert.NotNull(form.GetProperty("Website")); // honeypot field
            Assert.NotNull(form.GetProperty("Consent"));
        }

        // the only GET is the shared thank-you page
        var gets = Actions(type).Where(a => !IsPost(a)).Select(a => a.Name).ToList();
        Assert.Equal(new[] { "Thanks" }, gets);
    }

    [Fact]
    public void Public_capture_form_does_not_accept_the_source_or_owner_from_the_visitor()
    {
        var type = Web.GetTypes().Single(t => t.Name == "LeadCaptureController");
        var form = Actions(type).Where(IsPost).First().GetParameters().First().ParameterType;
        var names = form.GetProperties().Select(p => p.Name.ToLowerInvariant()).ToList();
        foreach (var forbidden in new[] { "sourcecode", "source", "sourceid", "owner", "owneruserid", "stageid", "stage", "score", "assignedto", "userid", "temperature", "teamid" })
            Assert.DoesNotContain(forbidden, names);
    }

    // ------------------------------------------------------------------------------------------ legacy screens

    [Theory]
    [InlineData("ConsultsController")]
    [InlineData("ContactsController")]
    public void Legacy_inquiry_screens_stay_permission_protected_while_they_redirect_to_leads(string name)
    {
        var type = Web.GetTypes().Single(t => t.Name == name && typeof(ControllerBase).IsAssignableFrom(t));
        foreach (var action in Actions(type))
            Assert.True(Perms(action).Count > 0, Name(action) + " has no [HasPermission]");
    }

    [Fact]
    public void Any_other_controller_that_uses_the_lead_services_directly_is_protected()
    {
        // anything outside the list above that talks to ILeadService / ILeadVisibility must still be permission protected or the public capture endpoint
        var leadServices = new[] { "ILeadService", "ILeadVisibility", "ILeadTaskService", "ILeadReportService", "ILeadImportExportService", "IAiTextService" };
        var offenders = new List<string>();
        foreach (var type in Web.GetTypes().Where(t => t.IsClass && !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t)))
        {
            if (Allowed.ContainsKey(type.Name) || type.Name == "LeadCaptureController") continue;
            var ctorTypes = type.GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType.Name);
            if (!ctorTypes.Any(leadServices.Contains)) continue;
            foreach (var action in Actions(type))
                if (Perms(action).Count == 0 && !action.GetCustomAttributes<AllowAnonymousAttribute>(true).Any()
                    && !type.GetCustomAttributes<AllowAnonymousAttribute>(true).Any())
                    offenders.Add(Name(action));
        }
        Assert.True(offenders.Count == 0, "unprotected: " + string.Join(", ", offenders));
    }
}
