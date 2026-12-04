using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace BakkahHolding.UiTests;

/// <summary>One isolated browser context and page, with console / page error / failed asset collection.</summary>
public sealed class UiSession : IAsyncDisposable
{
    private readonly UiFixture _fixture;
    private readonly List<string> _problems = new();

    public UiSession(UiFixture fixture, IBrowserContext context, IPage page)
    {
        _fixture = fixture;
        Context = context;
        Page = page;

        page.Console += (_, message) =>
        {
            // "Failed to load resource" lines are covered (for documents, scripts and styles) by the response check
            // below; a missing decorative image must not fail the suite.
            if (message.Type == "error" && !message.Text.StartsWith("Failed to load resource", StringComparison.Ordinal))
            {
                lock (_problems) _problems.Add("console.error: " + message.Text);
            }
        };
        page.PageError += (_, error) =>
        {
            lock (_problems) _problems.Add("pageerror: " + error);
        };
        page.Response += (_, response) =>
        {
            var type = response.Request.ResourceType;
            if (response.Status >= 400 && type is "script" or "stylesheet")
            {
                lock (_problems) _problems.Add($"HTTP {response.Status} for {type}: {response.Url}");
            }
        };
    }

    public IBrowserContext Context { get; }
    public IPage Page { get; }
    public string BaseUrl => _fixture.BaseUrl;

    public string Url(string path) => BaseUrl + path;

    /// <summary>Console errors, uncaught exceptions and failed script/style loads seen so far.</summary>
    public IReadOnlyList<string> Problems
    {
        get { lock (_problems) return _problems.ToList(); }
    }

    public void AssertNoProblems(string where)
    {
        var problems = Problems;
        Assert.True(problems.Count == 0, $"Browser problems on {where}:{Environment.NewLine}{string.Join(Environment.NewLine, problems)}");
    }

    public async Task<IResponse?> GotoAsync(string path)
    {
        return await Page.GotoAsync(Url(path), new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle });
    }

    /// <summary>Switches language through the same endpoint the header links use, then lands on <paramref name="path"/>.</summary>
    public async Task SetLanguageAsync(string culture, string path)
    {
        await GotoAsync($"/Localization/Set?culture={culture}&returnUrl={Uri.EscapeDataString(path)}");
    }

    /// <summary>Clicks the header theme toggle until html[data-theme] equals <paramref name="theme"/> ("light" or "dark").</summary>
    public async Task EnsureThemeAsync(string theme)
    {
        for (var i = 0; i < 3; i++)
        {
            var current = await Page.EvaluateAsync<string?>("() => document.documentElement.getAttribute('data-theme')");
            if (current == theme) return;
            await Page.Locator(".site-header [data-theme-toggle], .dash-topbar [data-theme-toggle]").First.ClickAsync();
        }
        var final = await Page.EvaluateAsync<string?>("() => document.documentElement.getAttribute('data-theme')");
        Assert.Equal(theme, final);
    }

    public async Task LoginAsync(string email, string password)
    {
        await GotoAsync("/Identity/Account/Login");
        await Page.Locator("#Input_Email").FillAsync(email);
        await Page.Locator("#Input_Password").FillAsync(password);
        await Page.Locator("#login-submit").ClickAsync();
        await Page.WaitForURLAsync(url => !url.Contains("/Account/Login", StringComparison.OrdinalIgnoreCase));
    }

    public async Task ScreenshotAsync(string name)
    {
        Directory.CreateDirectory(UiEnvironment.ArtifactsDirectory);
        var safe = Regex.Replace(name, "[^A-Za-z0-9._-]+", "_");
        await Page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(UiEnvironment.ArtifactsDirectory, safe + ".png"),
            FullPage = true
        });
    }

    /// <summary>Document scroll width minus viewport width; anything above 1px means a horizontal scrollbar.</summary>
    public async Task<int> HorizontalOverflowAsync()
    {
        return await Page.EvaluateAsync<int>(
            "() => Math.ceil(document.documentElement.scrollWidth - window.innerWidth)");
    }

    /// <summary>Lowest WCAG contrast ratio found for the body text colour and the first paragraphs against their real background.</summary>
    public async Task<double> LowestTextContrastAsync()
    {
        return await Page.EvaluateAsync<double>(ContrastScript);
    }

    public async ValueTask DisposeAsync()
    {
        try { await Context.CloseAsync(); } catch { /* browser already gone */ }
    }

    // Colours are normalised through a 2D canvas so any CSS colour syntax Chromium accepts (rgb, hsl, color-mix, oklch ...) works.
    private const string ContrastScript = """
        () => {
          const cv = document.createElement('canvas'); cv.width = 1; cv.height = 1;
          const ctx = cv.getContext('2d', { willReadFrequently: true });
          const parse = (c) => {
            ctx.clearRect(0, 0, 1, 1);
            ctx.fillStyle = '#000000';
            ctx.fillStyle = c;
            ctx.fillRect(0, 0, 1, 1);
            const d = ctx.getImageData(0, 0, 1, 1).data;
            return [d[0], d[1], d[2], d[3] / 255];
          };
          const over = (top, base) => {
            const a = top[3];
            return [top[0] * a + base[0] * (1 - a), top[1] * a + base[1] * (1 - a), top[2] * a + base[2] * (1 - a), 1];
          };
          const lum = (c) => {
            const f = (v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); };
            return 0.2126 * f(c[0]) + 0.7152 * f(c[1]) + 0.0722 * f(c[2]);
          };
          // returns null when a background image / gradient sits behind the element (cannot be measured reliably)
          const background = (el) => {
            const chain = [];
            for (let n = el; n; n = n.parentElement) chain.push(n);
            let base = [255, 255, 255, 1];
            for (let i = chain.length - 1; i >= 0; i--) {
              const cs = getComputedStyle(chain[i]);
              if (cs.backgroundImage && cs.backgroundImage !== 'none') return null;
              base = over(parse(cs.backgroundColor), base);
            }
            return base;
          };
          const ratio = (el) => {
            const bg = background(el);
            if (!bg) return null;
            const fg = over(parse(getComputedStyle(el).color), bg);
            const l1 = lum(fg), l2 = lum(bg);
            return (Math.max(l1, l2) + 0.05) / (Math.min(l1, l2) + 0.05);
          };
          let lowest = Infinity;
          const b = ratio(document.body);
          if (b !== null) lowest = Math.min(lowest, b);
          let seen = 0;
          for (const p of document.querySelectorAll('main p, main li')) {
            if (seen >= 8) break;
            if (!p.textContent || p.textContent.trim().length < 20) continue;
            const r = p.getBoundingClientRect();
            if (r.width === 0 || r.height === 0) continue;
            const v = ratio(p);
            if (v === null) continue;
            seen++;
            lowest = Math.min(lowest, v);
          }
          return lowest === Infinity ? 21 : lowest;
        }
        """;
}
