using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;

namespace BakkahHolding.Web.Services.Leads.Pipeline;

/// <summary>
/// LM2: renders a Razor partial to a string (the Kanban "load more" endpoint returns server-rendered, HTML-encoded cards inside
/// its JSON so the client never builds markup from data). Only view paths written in code are rendered, never user input.
/// </summary>
public sealed class LeadPartialRenderer
{
    private readonly IRazorViewEngine _engine;
    private readonly ITempDataProvider _tempData;

    public LeadPartialRenderer(IRazorViewEngine engine, ITempDataProvider tempData)
    {
        _engine = engine;
        _tempData = tempData;
    }

    public async Task<string> RenderAsync(HttpContext http, string viewPath, object model)
    {
        var actionContext = new ActionContext(http, http.GetRouteData() ?? new RouteData(), new ActionDescriptor());
        var result = _engine.GetView(null, viewPath, isMainPage: false);
        if (!result.Success) throw new InvalidOperationException("Partial view not found: " + viewPath);

        await using var writer = new StringWriter();
        var viewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary()) { Model = model };
        var tempData = new TempDataDictionary(http, _tempData);
        var viewContext = new ViewContext(actionContext, result.View, viewData, tempData, writer, new HtmlHelperOptions());
        await result.View.RenderAsync(viewContext);
        return writer.ToString();
    }
}
