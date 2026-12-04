using BakkahHolding.Domain.Common;
using BakkahHolding.Domain.Constants;

namespace BakkahHolding.Application.Navigation;

/// <summary>
/// One screen in the dashboards. The sidebar (_DashboardSidebar, module M2) is generated from this catalog,
/// filtered by the user's permissions. Routes may point at controllers that do not exist yet: the Url is a
/// plain conventional route ("/{Area}/{Controller}/{Action}"; Action "Index" is omitted).
/// Icon is a Bootstrap Icons name without the "bi-" prefix.
/// </summary>
public sealed record MenuCatalogItem(
    string Key, string LabelEn, string LabelBn, string Icon, string Area, string Controller, string Action,
    string Permission, string Group, int Order)
{
    public string Url => Action.Equals("Index", StringComparison.OrdinalIgnoreCase)
        ? $"/{Area}/{Controller}" : $"/{Area}/{Controller}/{Action}";

    public string Label(string? lang) => Bilingual.Pick(lang, LabelEn, LabelBn);
}

public sealed record MenuCatalogGroup(string Key, string LabelEn, string LabelBn, int Order)
{
    public string Label(string? lang) => Bilingual.Pick(lang, LabelEn, LabelBn);
}

public static class AdminMenuCatalog
{
    public const string AreaAdmin = "Admin";
    public const string AreaAgent = "Agent";
    public const string AreaUser = "User";

    public static readonly IReadOnlyList<MenuCatalogGroup> Groups = new List<MenuCatalogGroup>
    {
        new("overview", "Overview", "সংক্ষিপ্ত বিবরণ", 10),
        new("leads", "Leads", "লিড", 15),
        new("properties", "Properties", "প্রপার্টি", 20),
        new("sales", "Bookings & rent", "বুকিং ও ভাড়া", 30),
        new("payments", "Payments", "পেমেন্ট", 40),
        new("services", "Services", "সেবা", 50),
        new("content", "Content", "কনটেন্ট", 60),
        new("inquiries", "Inquiries", "অনুসন্ধান", 70),
        new("marketing", "Marketing", "মার্কেটিং", 80),
        new("people", "People & access", "মানুষ ও অ্যাক্সেস", 90),
        new("settings", "Site settings", "সাইট সেটিংস", 100),
        new("system", "System", "সিস্টেম", 110),
        new("account", "My account", "আমার অ্যাকাউন্ট", 200),
        new("agentarea", "Agent", "এজেন্ট", 210),
    };

    private static MenuCatalogItem A(string key, string en, string bn, string icon, string controller, string action,
        string permission, string group, int order, string area = AreaAdmin) =>
        new(key, en, bn, icon, area, controller, action, permission, group, order);

    public static readonly IReadOnlyList<MenuCatalogItem> Items = new List<MenuCatalogItem>
    {
        // ---- Overview
        A("dashboard", "Dashboard", "ড্যাশবোর্ড", "speedometer2", "Dashboard", "Index", Permissions.Dashboard.View, "overview", 10),

        // ---- Leads (LM1..LM6)
        A("leads", "Leads", "লিড", "person-lines-fill", "Leads", "Index", Permissions.Leads.ViewOwn, "leads", 10),
        A("lead-board", "Pipeline board", "পাইপলাইন বোর্ড", "kanban", "LeadBoard", "Index", Permissions.Leads.ViewOwn, "leads", 20),
        A("lead-tasks", "My tasks", "আমার টাস্ক", "check2-square", "LeadTasks", "Index", Permissions.Leads.ViewOwn, "leads", 30),
        A("lead-reports", "Lead reports", "লিড রিপোর্ট", "graph-up", "LeadReports", "Index", Permissions.Leads.Reports, "leads", 40),
        A("lead-import", "Import leads", "লিড ইমপোর্ট", "upload", "LeadImport", "Index", Permissions.Leads.Import, "leads", 50),
        A("lead-settings", "Lead settings", "লিড সেটিংস", "sliders2", "LeadSettings", "Index", Permissions.Leads.Settings, "leads", 60),

        // ---- Properties
        A("properties", "Properties", "প্রপার্টি", "building", "Properties", "Index", Permissions.Properties.View, "properties", 10),
        A("property-requests", "Listing requests", "লিস্টিং অনুরোধ", "inbox", "PropertyRequests", "Index", Permissions.Properties.Approve, "properties", 20),
        A("agents", "Agents", "এজেন্ট", "person-badge", "Agents", "Index", Permissions.Agents.View, "properties", 30),
        A("agent-requests", "Agent applications", "এজেন্ট আবেদন", "person-plus", "AgentRequests", "Index", Permissions.Agents.Applications, "properties", 40),
        A("projects", "Projects", "প্রকল্প", "diagram-3", "Projects", "Index", Permissions.Projects.View, "properties", 50),
        A("featured-areas", "Featured areas", "ফিচারড এলাকা", "geo-alt", "FeaturedAreas", "Index", Permissions.Marketing.FeaturedAreas, "properties", 60),
        A("locations", "Locations", "অবস্থান", "map", "Locations", "Countries", Permissions.Settings.Locations, "properties", 70),

        // ---- Bookings & rent
        A("bookings", "Bookings", "বুকিং", "calendar-check", "Bookings", "Index", Permissions.Bookings.View, "sales", 10),
        A("installments", "Installment plans", "কিস্তি পরিকল্পনা", "calendar2-range", "Installments", "Index", Permissions.Installments.View, "sales", 20),
        A("leases", "Leases", "ইজারা", "file-earmark-text", "Leases", "Index", Permissions.Leases.View, "sales", 30),
        A("rent-invoices", "Rent invoices", "ভাড়ার ইনভয়েস", "receipt", "RentInvoices", "Index", Permissions.Rent.Invoices, "sales", 40),

        // ---- Payments
        A("payments", "Payments", "পেমেন্ট", "credit-card", "Payments", "Index", Permissions.Payments.View, "payments", 10),
        A("bank-transfers", "Bank transfers", "ব্যাংক ট্রান্সফার", "bank", "BankTransfers", "Index", Permissions.Payments.BankTransfers, "payments", 20),
        A("payment-ledger", "Ledger", "লেজার", "journal-text", "PaymentLedger", "Index", Permissions.Payments.View, "payments", 30),
        A("payment-settings", "Payment settings", "পেমেন্ট সেটিংস", "gear", "PaymentSettings", "Index", Permissions.Settings.Payment, "payments", 40),

        // ---- Services
        A("service-requests", "Service requests", "সেবার অনুরোধ", "tools", "ServiceRequests", "Index", Permissions.Services.Requests, "services", 10),
        A("service-items", "Service catalog", "সেবার ক্যাটালগ", "grid", "ServiceItems", "Index", Permissions.Services.Catalog, "services", 20),
        A("service-categories", "Service categories", "সেবার ক্যাটাগরি", "tags", "ServiceCategories", "Index", Permissions.Services.Catalog, "services", 30),

        // ---- Content
        A("pages", "Pages", "পেজ", "file-earmark", "Pages", "Index", Permissions.Pages.View, "content", 10),
        A("blogs", "Blog posts", "ব্লগ পোস্ট", "journal-richtext", "Blogs", "Index", Permissions.Blogs.View, "content", 20),
        A("blog-tags", "Blog tags", "ব্লগ ট্যাগ", "hash", "BlogTags", "Index", Permissions.Blogs.View, "content", 30),
        A("faqs", "FAQs", "সাধারণ জিজ্ঞাসা", "question-circle", "FAQs", "Index", Permissions.Faqs.View, "content", 40),
        A("testimonials", "Testimonials", "প্রশংসাপত্র", "chat-quote", "Testimonials", "Index", Permissions.Testimonials.View, "content", 50),
        A("careers", "Careers", "ক্যারিয়ার", "briefcase", "Careers", "Index", Permissions.Careers.View, "content", 60),
        A("team-members", "Team members", "টিম সদস্য", "people", "TeamMembers", "Index", Permissions.Team.View, "content", 70),
        A("team-groups", "Team groups", "টিম গ্রুপ", "collection", "TeamGroups", "Index", Permissions.Team.Manage, "content", 80),

        // ---- Inquiries
        A("contacts", "Contact messages", "যোগাযোগের বার্তা", "envelope", "Contacts", "Index", Permissions.Contacts.View, "inquiries", 10),
        A("consults", "Consultations", "পরামর্শ", "headset", "Consults", "Index", Permissions.Consults.View, "inquiries", 20),

        // ---- Marketing
        A("subscribers", "Subscribers", "গ্রাহক", "send", "Subscribers", "Index", Permissions.Newsletter.View, "marketing", 10),
        A("campaigns", "Campaigns", "ক্যাম্পেইন", "megaphone", "Campaigns", "Index", Permissions.Campaigns.View, "marketing", 20),
        A("email-templates", "Email templates", "ইমেইল টেমপ্লেট", "envelope-paper", "EmailTemplates", "Index", Permissions.Marketing.EmailTemplates, "marketing", 30),
        A("promotions", "Promotions", "প্রচারণা", "percent", "Promotions", "Index", Permissions.Marketing.Promotions, "marketing", 40),

        // ---- People & access
        A("users", "Users", "ব্যবহারকারী", "person-gear", "Users", "Index", Permissions.Users.View, "people", 10),
        A("roles", "Roles & permissions", "ভূমিকা ও অনুমতি", "shield-lock", "Roles", "Index", Permissions.Roles.View, "people", 20),

        // ---- Site settings (module M3)
        A("settings-branding", "Branding", "ব্র্যান্ডিং", "palette", "SiteSettings", "Branding", Permissions.Settings.Branding, "settings", 10),
        A("settings-theme", "Theme colors", "থিম রং", "brush", "SiteSettings", "Theme", Permissions.Settings.Theme, "settings", 20),
        A("settings-contact", "Contact details", "যোগাযোগের তথ্য", "telephone", "SiteSettings", "Contact", Permissions.Settings.Contact, "settings", 30),
        A("settings-social", "Social links", "সোশ্যাল লিংক", "share", "SiteSettings", "Social", Permissions.Settings.Social, "settings", 40),
        A("settings-footer", "Footer", "ফুটার", "layout-text-window-reverse", "SiteSettings", "Footer", Permissions.Settings.Footer, "settings", 50),
        A("settings-seo", "SEO", "এসইও", "search", "SiteSettings", "Seo", Permissions.Settings.Seo, "settings", 60),
        A("settings-localization", "Language & currency", "ভাষা ও মুদ্রা", "translate", "SiteSettings", "Localization", Permissions.Settings.Localization, "settings", 70),
        A("settings-email", "Email & branding", "ইমেইল ও ব্র্যান্ডিং", "envelope-at", "SiteSettings", "EmailBranding", Permissions.Settings.Email, "settings", 80),
        A("settings-menus", "Menus", "মেনু", "list-nested", "Menus", "Index", Permissions.Settings.Menus, "settings", 90),
        A("settings-lookups", "Property types & categories", "প্রপার্টির ধরন ও ক্যাটাগরি", "sliders", "Settings", "Index", Permissions.Settings.Lookups, "settings", 100),
        A("settings-ai", "AI settings", "এআই সেটিংস", "stars", "AiSettings", "Index", Permissions.Ai.Settings, "settings", 110),

        // ---- System
        A("audit", "Audit log", "অডিট লগ", "clipboard-data", "AuditLogs", "Index", Permissions.Audit.View, "system", 10),

        // ---- Customer area (User)
        A("my-dashboard", "My dashboard", "আমার ড্যাশবোর্ড", "speedometer2", "Dashboard", "Index", Permissions.Customer.Dashboard, "account", 10, AreaUser),
        A("my-properties", "My listings", "আমার লিস্টিং", "building", "Properties", "Index", Permissions.Customer.Properties, "account", 20, AreaUser),
        A("my-favorites", "Favorites", "পছন্দের তালিকা", "heart", "Dashboard", "SavedProperties", Permissions.Customer.Favorites, "account", 30, AreaUser),
        A("my-bookings", "My bookings", "আমার বুকিং", "calendar-check", "Bookings", "Index", Permissions.Customer.Bookings, "account", 40, AreaUser),
        A("my-installments", "My installments", "আমার কিস্তি", "calendar2-range", "Installments", "Index", Permissions.Customer.Installments, "account", 50, AreaUser),
        A("my-payments", "My payments", "আমার পেমেন্ট", "credit-card", "Payments", "Index", Permissions.Customer.Payments, "account", 60, AreaUser),
        A("my-lease", "My lease", "আমার ইজারা", "house-door", "Leases", "Index", Permissions.Customer.Leases, "account", 70, AreaUser),
        A("my-rent", "Rent invoices", "ভাড়ার ইনভয়েস", "receipt", "RentInvoices", "Index", Permissions.Customer.RentInvoices, "account", 80, AreaUser),
        A("my-service-requests", "My service requests", "আমার সেবার অনুরোধ", "tools", "ServiceRequests", "Index", Permissions.Customer.ServiceRequests, "account", 90, AreaUser),
        A("provider-requests", "Assigned jobs", "বরাদ্দ করা কাজ", "wrench-adjustable", "ProviderRequests", "Index", Permissions.Services.Handle, "account", 100, AreaUser),
        A("my-messages", "Messages", "বার্তা", "chat-dots", "Messages", "Index", Permissions.Customer.Messages, "account", 110, AreaUser),
        A("my-agent-application", "Become an agent", "এজেন্ট হন", "person-plus", "AgentApplication", "Index", Permissions.Customer.AgentApplication, "account", 120, AreaUser),
        A("my-profile", "Profile", "প্রোফাইল", "person", "Dashboard", "Profile", Permissions.Customer.Profile, "account", 130, AreaUser),

        // ---- Agent area
        A("agent-dashboard", "Dashboard", "ড্যাশবোর্ড", "speedometer2", "Dashboard", "Index", Permissions.Agent.Dashboard, "agentarea", 10, AreaAgent),
        A("agent-properties", "My properties", "আমার প্রপার্টি", "building", "Properties", "Index", Permissions.Agent.Properties, "agentarea", 20, AreaAgent),
        A("agent-inquiries", "Inquiries", "অনুসন্ধান", "inbox", "Inquiries", "Index", Permissions.Agent.Inquiries, "agentarea", 30, AreaAgent),
        A("agent-messages", "Messages", "বার্তা", "chat-dots", "Messages", "Index", Permissions.Agent.Messages, "agentarea", 40, AreaAgent),
    };

    /// <summary>The lead view scopes are hierarchical: View all or View team also opens every screen that asks for View own.</summary>
    private static bool CanSee(string permission, Func<string, bool> can) =>
        can(permission) || (permission == Permissions.Leads.ViewOwn && (can(Permissions.Leads.ViewTeam) || can(Permissions.Leads.ViewAll)));

    /// <summary>Screens of an area the user may see, grouped and ordered. <paramref name="can"/> is IViewPermission.Can.</summary>
    public static IReadOnlyList<(MenuCatalogGroup Group, IReadOnlyList<MenuCatalogItem> Items)> For(string area, Func<string, bool> can)
    {
        var visible = Items.Where(i => i.Area.Equals(area, StringComparison.OrdinalIgnoreCase) && CanSee(i.Permission, can)).ToList();
        return Groups
            .OrderBy(g => g.Order)
            .Select(g => (g, (IReadOnlyList<MenuCatalogItem>)visible.Where(i => i.Group == g.Key).OrderBy(i => i.Order).ToList()))
            .Where(x => x.Item2.Count > 0)
            .ToList();
    }
}
