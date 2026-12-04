using Microsoft.AspNetCore.Razor.TagHelpers;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.TagHelpers;

/// <summary>
/// Hides any element the current user may not see: &lt;a asp-permission="properties.create"&gt;...&lt;/a&gt;.
/// Several keys separated by '|' mean any-of. This is a UI convenience only; every action must still be
/// protected with [HasPermission].
/// </summary>
[HtmlTargetElement(Attributes = "asp-permission")]
public sealed class PermissionTagHelper : TagHelper
{
    private readonly IViewPermission _permission;

    public PermissionTagHelper(IViewPermission permission) => _permission = permission;

    [HtmlAttributeName("asp-permission")]
    public string? Permission { get; set; }

    public override int Order => -1000; // run before other helpers so nothing renders for hidden elements

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.Attributes.RemoveAll("asp-permission");
        if (string.IsNullOrWhiteSpace(Permission) || !_permission.Can(Permission))
        {
            output.SuppressOutput();
        }
    }
}
