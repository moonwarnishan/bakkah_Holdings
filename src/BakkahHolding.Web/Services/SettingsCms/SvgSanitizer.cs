using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace BakkahHolding.Web.Services.SettingsCms;

/// <summary>
/// Allow-list validator for uploaded SVG logos. The file must be well-formed XML (DTDs prohibited), every element must be
/// in the SVG namespace and on the allow-list (no script, foreignObject, animation or set elements), event-handler
/// attributes are rejected and links may only point at in-document fragments (#id).
/// </summary>
public static class SvgSanitizer
{
    private const string SvgNs = "http://www.w3.org/2000/svg";

    private static readonly HashSet<string> AllowedElements = new(StringComparer.Ordinal)
    {
        "svg", "g", "path", "rect", "circle", "ellipse", "line", "polyline", "polygon", "defs", "linearGradient",
        "radialGradient", "stop", "clipPath", "mask", "title", "desc", "use", "symbol", "text", "tspan", "style"
    };

    private static readonly Regex UnsafeCss = new(@"@import|javascript|expression|behaviou?r|url\s*\(\s*[""']?\s*(?!#)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static bool IsSafe(byte[] bytes)
    {
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersFromEntities = 0 };
            using var ms = new MemoryStream(bytes);
            using var reader = XmlReader.Create(ms, settings);
            var doc = XDocument.Load(reader);
            var root = doc.Root;
            if (root == null || root.Name != XName.Get("svg", SvgNs)) return false;
            foreach (var el in root.DescendantsAndSelf())
            {
                if (el.Name.NamespaceName != SvgNs || !AllowedElements.Contains(el.Name.LocalName)) return false;
                if (el.Name.LocalName == "style" && UnsafeCss.IsMatch(el.Value)) return false;
                foreach (var a in el.Attributes())
                {
                    var local = a.Name.LocalName;
                    if (a.IsNamespaceDeclaration)
                    {
                        if (a.Value.Contains("script", StringComparison.OrdinalIgnoreCase)) return false;
                        continue;
                    }
                    if (local.StartsWith("on", StringComparison.OrdinalIgnoreCase)) return false;
                    if (a.Name.NamespaceName.Length > 0 && a.Name.NamespaceName != "http://www.w3.org/1999/xlink"
                        && a.Name.NamespaceName != "http://www.w3.org/XML/1998/namespace") return false;
                    var v = a.Value.Trim();
                    if (local.Equals("href", StringComparison.OrdinalIgnoreCase) && !v.StartsWith('#')) return false;
                    if (local.Equals("style", StringComparison.OrdinalIgnoreCase) && UnsafeCss.IsMatch(v)) return false;
                    if (Regex.IsMatch(v, @"^\s*(javascript|data|vbscript)\s*:", RegexOptions.IgnoreCase)) return false;
                    if (v.Contains("url(", StringComparison.OrdinalIgnoreCase) && UnsafeCss.IsMatch(v)) return false;
                }
            }
            return true;
        }
        catch (XmlException) { return false; }
        catch (Exception) { return false; }
    }
}
