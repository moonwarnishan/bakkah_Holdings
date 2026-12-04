namespace BakkahHolding.Domain.Constants;

/// <summary>
/// Application-wide constants
/// </summary>
public static class AppConstants
{
    /// <summary>
    /// User roles
    /// </summary>
    public static class Roles
    {
        /// <summary>Legacy alias: the old "Admin" role is now SuperAdmin. Prefer [HasPermission] and RoleNames.</summary>
        public const string Admin = RoleNames.SuperAdmin;
        public const string User = RoleNames.User;
        public const string Agent = RoleNames.Agent;
    }

    /// <summary>
    /// Area names
    /// </summary>
    public static class Areas
    {
        public const string Admin = "Admin";
        public const string User = "User";
        public const string Agent = "Agent";
    }

    /// <summary>
    /// Controller names
    /// </summary>
    public static class Controllers
    {
        public const string Home = "Home";
        public const string Account = "Account";
        public const string Dashboard = "Dashboard";
        public const string Property = "Property";
        public const string Properties = "Properties";
        public const string Agent = "Agent";
        public const string Agents = "Agents";
        public const string Blog = "Blog";
        public const string Blogs = "Blogs";
        public const string Contact = "Contact";
        public const string Contacts = "Contacts";
        public const string Projects = "Projects";
        public const string Testimonials = "Testimonials";
        public const string Users = "Users";
        public const string Settings = "Settings";
    }

    /// <summary>
    /// Action names
    /// </summary>
    public static class Actions
    {
        public const string Index = "Index";
        public const string Create = "Create";
        public const string Edit = "Edit";
        public const string Delete = "Delete";
        public const string Details = "Details";
        public const string Login = "Login";
        public const string Register = "Register";
        public const string Logout = "Logout";
        public const string Profile = "Profile";
    }

    /// <summary>
    /// Default admin account (the password comes from configuration "Seed:AdminPassword")
    /// </summary>
    public static class DefaultAdmin
    {
        public const string Email = "admin@bakkahholdings.com";
        public const string FirstName = "Admin";
        public const string LastName = "User";
    }

    /// <summary>
    /// Route patterns
    /// </summary>
    public static class Routes
    {
        public const string AdminDashboard = "/Admin/Dashboard";
        public const string UserDashboard = "/User/Dashboard";
        public const string AgentDashboard = "/Agent/Dashboard";
        public const string Home = "/";
    }

    /// <summary>
    /// Validation messages
    /// </summary>
    public static class Messages
    {
        public const string InvalidCredentials = "Invalid email or password.";
        public const string AccountLockedOut = "Account locked out. Please try again later.";
        public const string PasswordMismatch = "Passwords do not match.";
        public const string FillRequiredFields = "Please fill in all required fields.";
        public const string ProfileUpdated = "Profile updated successfully!";
        public const string RegistrationSuccess = "Registration successful!";
    }

    /// <summary>
    /// Pagination defaults
    /// </summary>
    public static class Pagination
    {
        public const int DefaultPageSize = 10;
        public const int MaxPageSize = 100;
    }
}
