using System.Reflection;

namespace BakkahHolding.Domain.Constants;

/// <summary>One grantable permission with bilingual display names (shown in the role matrix).</summary>
public sealed record PermissionDefinition(
    string Key, string NameEn, string NameBn, string Group, string GroupEn, string GroupBn)
{
    public string Name(string? lang) => Common.Bilingual.Pick(lang, NameEn, NameBn);
    public string GroupName(string? lang) => Common.Bilingual.Pick(lang, GroupEn, GroupBn);
}

/// <summary>
/// THE permission catalog. Keys are used in [HasPermission(...)], asp-permission, menu catalog and role
/// claims (claim type "permission"). Never rename a key once released: it is stored in role claims.
/// To add a permission: add a const here AND a row in <see cref="Definitions"/> (a unit test enforces both).
/// SuperAdmin bypasses every check.
/// </summary>
public static class Permissions
{
    public static class Dashboard { public const string View = "dashboard.view"; }

    public static class Properties
    {
        public const string View = "properties.view";
        public const string Create = "properties.create";
        public const string Edit = "properties.edit";
        public const string Delete = "properties.delete";
        public const string Approve = "properties.approve";
    }

    public static class Agents
    {
        public const string View = "agents.view";
        public const string Create = "agents.create";
        public const string Edit = "agents.edit";
        public const string Delete = "agents.delete";
        public const string Applications = "agents.applications";
    }

    public static class Blogs
    {
        public const string View = "blogs.view";
        public const string Create = "blogs.create";
        public const string Edit = "blogs.edit";
        public const string Delete = "blogs.delete";
        /// <summary>High-trust: publish raw HTML/JavaScript posts. Deliberately separate from Blogs.Edit.</summary>
        public const string RawHtml = "blogs.rawhtml";
    }

    public static class Pages
    {
        public const string View = "pages.view";
        public const string Create = "pages.create";
        public const string Edit = "pages.edit";
        public const string Delete = "pages.delete";
    }

    public static class Faqs
    {
        public const string View = "faqs.view";
        public const string Manage = "faqs.manage";
    }

    public static class Testimonials
    {
        public const string View = "testimonials.view";
        public const string Manage = "testimonials.manage";
    }

    public static class Projects
    {
        public const string View = "projects.view";
        public const string Create = "projects.create";
        public const string Edit = "projects.edit";
        public const string Delete = "projects.delete";
    }

    public static class Careers
    {
        public const string View = "careers.view";
        public const string Manage = "careers.manage";
        public const string Applications = "careers.applications";
    }

    public static class Contacts
    {
        public const string View = "contacts.view";
        public const string Reply = "contacts.reply";
        public const string Delete = "contacts.delete";
    }

    public static class Consults
    {
        public const string View = "consults.view";
        public const string Manage = "consults.manage";
    }

    public static class Newsletter
    {
        public const string View = "newsletter.view";
        public const string Manage = "newsletter.manage";
    }

    public static class Campaigns
    {
        public const string View = "campaigns.view";
        public const string Manage = "campaigns.manage";
    }

    public static class Marketing
    {
        public const string Promotions = "marketing.promotions";
        public const string FeaturedAreas = "marketing.featuredAreas";
        public const string EmailTemplates = "marketing.emailTemplates";
    }

    public static class Users
    {
        public const string View = "users.view";
        public const string Create = "users.create";
        public const string Edit = "users.edit";
        public const string Delete = "users.delete";
        public const string AssignRoles = "users.assignRoles";
        public const string Impersonate = "users.impersonate";
    }

    public static class Roles
    {
        public const string View = "roles.view";
        public const string Manage = "roles.manage";
    }

    public static class Settings
    {
        public const string Branding = "settings.branding";
        public const string Theme = "settings.theme";
        public const string Contact = "settings.contact";
        public const string Social = "settings.social";
        public const string Footer = "settings.footer";
        public const string Seo = "settings.seo";
        public const string Localization = "settings.localization";
        public const string Email = "settings.email";
        public const string Payment = "settings.payment";
        public const string Menus = "settings.menus";
        public const string Lookups = "settings.lookups";
        public const string Locations = "settings.locations";
    }

    public static class Team
    {
        public const string View = "team.view";
        public const string Manage = "team.manage";
    }

    public static class Services
    {
        public const string Catalog = "services.catalog";
        public const string Requests = "services.requests";
        public const string Assign = "services.assign";
        /// <summary>Service provider: see and update requests assigned to me.</summary>
        public const string Handle = "services.handle";
    }

    public static class Payments
    {
        public const string View = "payments.view";
        public const string Manage = "payments.manage";
        public const string BankTransfers = "payments.bankTransfers";
        public const string Refund = "payments.refund";
    }

    public static class Bookings
    {
        public const string View = "bookings.view";
        public const string Manage = "bookings.manage";
    }

    public static class Installments
    {
        public const string View = "installments.view";
        public const string Manage = "installments.manage";
    }

    public static class Leases
    {
        public const string View = "leases.view";
        public const string Manage = "leases.manage";
    }

    public static class Rent
    {
        public const string Invoices = "rent.invoices";
    }

    public static class Audit { public const string View = "audit.view"; }

    /// <summary>
    /// Leads (CRM). The three view scopes are hierarchical in ILeadVisibility: view.all includes view.team includes view.own.
    /// The sidebar uses view.own as its gate, so a role that holds team or all MUST also hold own (the default grants do).
    /// </summary>
    public static class Leads
    {
        public const string ViewOwn = "leads.view.own";
        public const string ViewTeam = "leads.view.team";
        public const string ViewAll = "leads.view.all";
        public const string Create = "leads.create";
        public const string Edit = "leads.edit";
        public const string Assign = "leads.assign";
        public const string Delete = "leads.delete";
        public const string Export = "leads.export";
        public const string Import = "leads.import";
        /// <summary>Pipeline stages, sources, lost reasons, tags, teams, assignment rules, scoring rules, SLA / stale settings.</summary>
        public const string Settings = "leads.settings";
        public const string Reports = "leads.reports";
        /// <summary>Convert a lead to a booking, lease or service request.</summary>
        public const string Convert = "leads.convert";
        /// <summary>Manual merge / unmerge of duplicate leads.</summary>
        public const string Merge = "leads.merge";
        /// <summary>Anonymize / permanently delete personal data of a lead (privacy request).</summary>
        public const string Privacy = "leads.privacy";
    }

    public static class Ai
    {
        /// <summary>Use AI assistance (summary, suggested reply, extraction ...) on leads the user may already see.</summary>
        public const string Use = "ai.use";
        /// <summary>Choose the AI provider, API key, limits and per-feature switches.</summary>
        public const string Settings = "ai.settings";
    }

    /// <summary>Agent area (an agent's own listings and inquiries).</summary>
    public static class Agent
    {
        public const string Dashboard = "agent.dashboard";
        public const string Properties = "agent.properties";
        public const string Inquiries = "agent.inquiries";
        public const string Messages = "agent.messages";
    }

    /// <summary>Customer-facing permissions (granted to the User role by default).</summary>
    public static class Customer
    {
        public const string Dashboard = "user.dashboard";
        public const string Profile = "user.profile";
        public const string Properties = "user.properties";
        public const string Favorites = "user.favorites";
        public const string Messages = "user.messages";
        public const string AgentApplication = "user.agentApplication";
        public const string Bookings = "user.bookings";
        public const string Installments = "user.installments";
        public const string Payments = "user.payments";
        public const string Leases = "user.leases";
        public const string RentInvoices = "user.rentInvoices";
        public const string ServiceRequests = "user.serviceRequests";
    }

    // ------------------------------------------------------------------------------------------
    // Catalog rows (group id, English group, Bangla group, then keys with EN / BN names)
    // ------------------------------------------------------------------------------------------
    private static PermissionDefinition D(string key, string en, string bn, string g, string gEn, string gBn) =>
        new(key, en, bn, g, gEn, gBn);

    public static readonly IReadOnlyList<PermissionDefinition> Definitions = BuildDefinitions();

    private static List<PermissionDefinition> BuildDefinitions()
    {
        var l = new List<PermissionDefinition>();
        void G(string g, string gEn, string gBn, params (string key, string en, string bn)[] items)
        {
            foreach (var i in items) l.Add(D(i.key, i.en, i.bn, g, gEn, gBn));
        }

        G("dashboard", "Dashboard", "ড্যাশবোর্ড",
            (Dashboard.View, "View admin dashboard", "অ্যাডমিন ড্যাশবোর্ড দেখা"));

        G("properties", "Properties", "প্রপার্টি",
            (Properties.View, "View properties", "প্রপার্টি দেখা"),
            (Properties.Create, "Create properties", "প্রপার্টি তৈরি করা"),
            (Properties.Edit, "Edit properties", "প্রপার্টি সম্পাদনা"),
            (Properties.Delete, "Delete properties", "প্রপার্টি মুছে ফেলা"),
            (Properties.Approve, "Approve / verify listings", "লিস্টিং অনুমোদন ও যাচাই"));

        G("agents", "Agents", "এজেন্ট",
            (Agents.View, "View agents", "এজেন্ট দেখা"),
            (Agents.Create, "Create agents", "এজেন্ট তৈরি করা"),
            (Agents.Edit, "Edit agents", "এজেন্ট সম্পাদনা"),
            (Agents.Delete, "Delete agents", "এজেন্ট মুছে ফেলা"),
            (Agents.Applications, "Review agent applications", "এজেন্ট আবেদন পর্যালোচনা"));

        G("blogs", "Blog", "ব্লগ",
            (Blogs.View, "View blog posts", "ব্লগ পোস্ট দেখা"),
            (Blogs.Create, "Create blog posts", "ব্লগ পোস্ট তৈরি করা"),
            (Blogs.Edit, "Edit blog posts", "ব্লগ পোস্ট সম্পাদনা"),
            (Blogs.Delete, "Delete blog posts", "ব্লগ পোস্ট মুছে ফেলা"),
            (Blogs.RawHtml, "Publish raw HTML posts (high trust)", "র-এইচটিএমএল পোস্ট প্রকাশ (উচ্চ বিশ্বাস)"));

        G("pages", "Pages", "পেজ",
            (Pages.View, "View pages", "পেজ দেখা"),
            (Pages.Create, "Create pages", "পেজ তৈরি করা"),
            (Pages.Edit, "Edit pages", "পেজ সম্পাদনা"),
            (Pages.Delete, "Delete pages", "পেজ মুছে ফেলা"));

        G("faqs", "FAQs", "সাধারণ জিজ্ঞাসা",
            (Faqs.View, "View FAQs", "জিজ্ঞাসা দেখা"),
            (Faqs.Manage, "Manage FAQs", "জিজ্ঞাসা পরিচালনা"));

        G("testimonials", "Testimonials", "প্রশংসাপত্র",
            (Testimonials.View, "View testimonials", "প্রশংসাপত্র দেখা"),
            (Testimonials.Manage, "Manage testimonials", "প্রশংসাপত্র পরিচালনা"));

        G("projects", "Projects", "প্রকল্প",
            (Projects.View, "View projects", "প্রকল্প দেখা"),
            (Projects.Create, "Create projects", "প্রকল্প তৈরি করা"),
            (Projects.Edit, "Edit projects", "প্রকল্প সম্পাদনা"),
            (Projects.Delete, "Delete projects", "প্রকল্প মুছে ফেলা"));

        G("careers", "Careers", "ক্যারিয়ার",
            (Careers.View, "View jobs", "চাকরির পদ দেখা"),
            (Careers.Manage, "Manage jobs", "চাকরির পদ পরিচালনা"),
            (Careers.Applications, "View job applications", "চাকরির আবেদন দেখা"));

        G("inquiries", "Inquiries", "অনুসন্ধান",
            (Contacts.View, "View contact messages", "যোগাযোগের বার্তা দেখা"),
            (Contacts.Reply, "Reply to contact messages", "যোগাযোগের বার্তায় উত্তর দেওয়া"),
            (Contacts.Delete, "Delete contact messages", "যোগাযোগের বার্তা মুছে ফেলা"),
            (Consults.View, "View consultation requests", "পরামর্শের অনুরোধ দেখা"),
            (Consults.Manage, "Manage consultation requests", "পরামর্শের অনুরোধ পরিচালনা"));

        G("marketing", "Marketing", "মার্কেটিং",
            (Newsletter.View, "View newsletter subscribers", "নিউজলেটার গ্রাহক দেখা"),
            (Newsletter.Manage, "Manage newsletter subscribers", "নিউজলেটার গ্রাহক পরিচালনা"),
            (Campaigns.View, "View email campaigns", "ইমেইল ক্যাম্পেইন দেখা"),
            (Campaigns.Manage, "Manage email campaigns", "ইমেইল ক্যাম্পেইন পরিচালনা"),
            (Marketing.Promotions, "Manage promotions", "প্রচারণা পরিচালনা"),
            (Marketing.FeaturedAreas, "Manage featured areas", "ফিচারড এলাকা পরিচালনা"),
            (Marketing.EmailTemplates, "Manage email templates", "ইমেইল টেমপ্লেট পরিচালনা"));

        G("users", "Users", "ব্যবহারকারী",
            (Users.View, "View users", "ব্যবহারকারী দেখা"),
            (Users.Create, "Create users", "ব্যবহারকারী তৈরি করা"),
            (Users.Edit, "Edit users", "ব্যবহারকারী সম্পাদনা"),
            (Users.Delete, "Deactivate / delete users", "ব্যবহারকারী নিষ্ক্রিয় / মুছে ফেলা"),
            (Users.AssignRoles, "Assign roles to users", "ব্যবহারকারীকে ভূমিকা দেওয়া"),
            (Users.Impersonate, "Impersonate users", "ব্যবহারকারী হিসেবে প্রবেশ"));

        G("roles", "Roles & permissions", "ভূমিকা ও অনুমতি",
            (Roles.View, "View roles", "ভূমিকা দেখা"),
            (Roles.Manage, "Create roles and edit permissions", "ভূমিকা তৈরি ও অনুমতি সম্পাদনা"));

        G("settings", "Site settings", "সাইট সেটিংস",
            (Settings.Branding, "Branding (name, logo, favicon)", "ব্র্যান্ডিং (নাম, লোগো, ফেভিকন)"),
            (Settings.Theme, "Theme colors", "থিম রং"),
            (Settings.Contact, "Contact details", "যোগাযোগের তথ্য"),
            (Settings.Social, "Social links", "সোশ্যাল লিংক"),
            (Settings.Footer, "Footer content", "ফুটার কনটেন্ট"),
            (Settings.Seo, "SEO defaults", "এসইও ডিফল্ট"),
            (Settings.Localization, "Language and currency", "ভাষা ও মুদ্রা"),
            (Settings.Email, "Email settings and branding", "ইমেইল সেটিংস ও ব্র্যান্ডিং"),
            (Settings.Payment, "Payment gateway and rules", "পেমেন্ট গেটওয়ে ও নিয়ম"),
            (Settings.Menus, "Header and footer menus", "হেডার ও ফুটার মেনু"),
            (Settings.Lookups, "Property types and categories", "প্রপার্টির ধরন ও ক্যাটাগরি"),
            (Settings.Locations, "Locations", "অবস্থান"));

        G("team", "Team / Board", "টিম / বোর্ড",
            (Team.View, "View team members", "টিম সদস্য দেখা"),
            (Team.Manage, "Manage team members and groups", "টিম সদস্য ও গ্রুপ পরিচালনা"));

        G("services", "Services", "সেবা",
            (Services.Catalog, "Manage service catalog", "সেবার ক্যাটালগ পরিচালনা"),
            (Services.Requests, "View and manage service requests", "সেবার অনুরোধ দেখা ও পরিচালনা"),
            (Services.Assign, "Assign requests to providers", "সেবাদাতাকে অনুরোধ বরাদ্দ"),
            (Services.Handle, "Handle assigned service requests", "বরাদ্দ করা সেবার অনুরোধ সম্পন্ন করা"));

        G("payments", "Payments", "পেমেন্ট",
            (Payments.View, "View payments and ledger", "পেমেন্ট ও লেজার দেখা"),
            (Payments.Manage, "Manage payments", "পেমেন্ট পরিচালনা"),
            (Payments.BankTransfers, "Confirm bank transfers", "ব্যাংক ট্রান্সফার নিশ্চিত করা"),
            (Payments.Refund, "Record refunds", "রিফান্ড রেকর্ড করা"));

        G("bookings", "Bookings", "বুকিং",
            (Bookings.View, "View bookings", "বুকিং দেখা"),
            (Bookings.Manage, "Manage bookings", "বুকিং পরিচালনা"),
            (Installments.View, "View installment plans", "কিস্তি পরিকল্পনা দেখা"),
            (Installments.Manage, "Manage installment plans", "কিস্তি পরিকল্পনা পরিচালনা"));

        G("rent", "Leases & rent", "ইজারা ও ভাড়া",
            (Leases.View, "View leases", "ইজারা দেখা"),
            (Leases.Manage, "Manage leases", "ইজারা পরিচালনা"),
            (Rent.Invoices, "View and manage rent invoices", "ভাড়ার ইনভয়েস দেখা ও পরিচালনা"));

        G("audit", "Audit", "অডিট",
            (Audit.View, "View audit log", "অডিট লগ দেখা"));

        G("leads", "Leads", "লিড",
            (Leads.ViewOwn, "View own leads", "নিজের লিড দেখা"),
            (Leads.ViewTeam, "View team leads", "টিমের লিড দেখা"),
            (Leads.ViewAll, "View all leads", "সব লিড দেখা"),
            (Leads.Create, "Create leads", "লিড তৈরি করা"),
            (Leads.Edit, "Edit leads, log activity and tasks", "লিড সম্পাদনা, কার্যক্রম ও টাস্ক লগ"),
            (Leads.Assign, "Assign leads", "লিড বরাদ্দ করা"),
            (Leads.Delete, "Delete leads", "লিড মুছে ফেলা"),
            (Leads.Export, "Export leads", "লিড এক্সপোর্ট"),
            (Leads.Import, "Import leads (CSV)", "লিড ইমপোর্ট (সিএসভি)"),
            (Leads.Settings, "Lead settings (pipeline, sources, rules, SLA)", "লিড সেটিংস (পাইপলাইন, সোর্স, নিয়ম, এসএলএ)"),
            (Leads.Reports, "Lead reports", "লিড রিপোর্ট"),
            (Leads.Convert, "Convert leads to booking, lease or service request", "লিডকে বুকিং, ইজারা বা সেবার অনুরোধে রূপান্তর"),
            (Leads.Merge, "Merge and unmerge duplicate leads", "ডুপ্লিকেট লিড মার্জ ও আনমার্জ"),
            (Leads.Privacy, "Anonymize lead personal data", "লিডের ব্যক্তিগত তথ্য অজ্ঞাত করা"));

        G("ai", "AI assistant", "এআই সহকারী",
            (Ai.Use, "Use AI assistance", "এআই সহায়তা ব্যবহার"),
            (Ai.Settings, "AI provider, API key and limits", "এআই প্রোভাইডার, এপিআই কী ও সীমা"));

        G("agent", "Agent area", "এজেন্ট এলাকা",
            (Agent.Dashboard, "Agent dashboard", "এজেন্ট ড্যাশবোর্ড"),
            (Agent.Properties, "Manage own listings", "নিজের লিস্টিং পরিচালনা"),
            (Agent.Inquiries, "View inquiries", "অনুসন্ধান দেখা"),
            (Agent.Messages, "Agent messages", "এজেন্ট বার্তা"));

        G("customer", "My account", "আমার অ্যাকাউন্ট",
            (Customer.Dashboard, "My dashboard", "আমার ড্যাশবোর্ড"),
            (Customer.Profile, "My profile", "আমার প্রোফাইল"),
            (Customer.Properties, "My listings", "আমার লিস্টিং"),
            (Customer.Favorites, "My favorites", "আমার পছন্দের তালিকা"),
            (Customer.Messages, "My messages", "আমার বার্তা"),
            (Customer.AgentApplication, "Apply to become an agent", "এজেন্ট হওয়ার আবেদন"),
            (Customer.Bookings, "My bookings", "আমার বুকিং"),
            (Customer.Installments, "My installments", "আমার কিস্তি"),
            (Customer.Payments, "My payments", "আমার পেমেন্ট"),
            (Customer.Leases, "My lease", "আমার ইজারা"),
            (Customer.RentInvoices, "My rent invoices", "আমার ভাড়ার ইনভয়েস"),
            (Customer.ServiceRequests, "My service requests", "আমার সেবার অনুরোধ"));

        return l;
    }

    public static IReadOnlyList<string> AllKeys { get; } = Definitions.Select(d => d.Key).ToList();

    private static readonly HashSet<string> KeySet = new(Definitions.Select(d => d.Key), StringComparer.OrdinalIgnoreCase);

    public static bool IsKnown(string? key) => key != null && KeySet.Contains(key);

    /// <summary>All const string keys declared in the nested classes (used by tests to keep the catalog in sync).</summary>
    public static IEnumerable<string> ReflectConstKeys() =>
        typeof(Permissions).GetNestedTypes(BindingFlags.Public | BindingFlags.Static)
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy))
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!);

    private static IEnumerable<string> Customer_All() => AllKeys.Where(k => k.StartsWith("user.", StringComparison.Ordinal));

    /// <summary>Default permission grants per system role (seeded once; admins can then edit the matrix).</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> DefaultRoleGrants { get; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            // SuperAdmin bypasses checks, but is also granted everything so the matrix shows it ticked.
            [RoleNames.SuperAdmin] = AllKeys,
            [RoleNames.User] = Customer_All().ToList(),
            [RoleNames.Agent] = Customer_All()
                .Concat(new[] { Agent.Dashboard, Agent.Properties, Agent.Inquiries, Agent.Messages,
                    Leads.ViewOwn, Leads.Create, Leads.Edit }).ToList(),
            [RoleNames.ServiceProvider] = Customer_All()
                .Where(k => k is Customer.Dashboard or Customer.Profile or Customer.Messages)
                .Concat(new[] { Services.Handle }).ToList(),
            [RoleNames.Accountant] = new[]
            {
                Dashboard.View, Payments.View, Payments.Manage, Payments.BankTransfers,
                Bookings.View, Installments.View, Leases.View, Rent.Invoices,
                Customer.Dashboard, Customer.Profile, Customer.Messages
            }
        };
}
