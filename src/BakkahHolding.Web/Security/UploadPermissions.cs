using BakkahHolding.Domain.Constants;

namespace BakkahHolding.Web.Security;

/// <summary>Maps private /uploads sub-folders to the permission that may open them.</summary>
public static class UploadPermissions
{
    /// <summary>The permission required for the path, or null when the folder is not known (deny).</summary>
    public static string? RequiredFor(PathString path)
    {
        if (path.StartsWithSegments("/uploads/cv")) return Permissions.Careers.Applications;
        if (path.StartsWithSegments("/uploads/agent-applications")) return Permissions.Agents.Applications;
        return null;
    }
}
