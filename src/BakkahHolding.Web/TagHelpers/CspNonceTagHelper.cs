using Microsoft.AspNetCore.Razor.TagHelpers;

namespace BakkahHolding.Web.TagHelpers;

/// <summary>
/// Tag helper to add CSP nonce attribute to script and style tags
/// Usage: <script asp-add-nonce="true">...</script>
/// </summary>
[HtmlTargetElement("script", Attributes = "asp-add-nonce")]
[HtmlTargetElement("style", Attributes = "asp-add-nonce")]
public class CspNonceTagHelper : TagHelper
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public CspNonceTagHelper(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    [HtmlAttributeName("asp-add-nonce")]
    public bool AddNonce { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        if (!AddNonce) return;

        var httpContext = _httpContextAccessor.HttpContext;
        if (httpContext?.Items["CSPNonce"] is string nonce)
        {
            output.Attributes.SetAttribute("nonce", nonce);
        }

        // Remove our custom attribute from output
        output.Attributes.RemoveAll("asp-add-nonce");
    }
}
