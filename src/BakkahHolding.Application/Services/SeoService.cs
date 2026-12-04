using System.Globalization;
using System.Text.Json;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.SettingsCms;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Common;

namespace BakkahHolding.Application.Services;

/// <summary>
/// Builds SEO meta data and schema.org JSON-LD. Company name, site address, description, keywords, contact details,
/// social profiles, images and currency all come from <see cref="ISiteSettings"/> (Admin &gt; Settings &gt; Branding,
/// Contact, Social, SEO and Language &amp; currency), so nothing about the brand is hardcoded here.
/// </summary>
public class SeoService : ISeoService
{
    // C# anonymous types can't have "@context"/"@type"/"@id" members (`@context = ...` is just a
    // verbatim identifier named "context"), so the JSON-LD went out without the @ and was invalid.
    private sealed class JsonLdNamingPolicy : JsonNamingPolicy
    {
        public override string ConvertName(string name) => name is "context" or "type" or "id" ? "@" + name : name;
    }

    private static readonly JsonSerializerOptions JsonLd = new() { WriteIndented = false, PropertyNamingPolicy = new JsonLdNamingPolicy() };
    private static readonly JsonSerializerOptions JsonLdSkipNulls = new(JsonLd) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    /// <summary>ISO country of the business, used for schema.org addresses and the geo.region meta tag.</summary>
    private const string CountryCode = "BD";

    private readonly ISiteSettings _settings;
    private readonly IMoneyFormatter _money;

    public SeoService(ISiteSettings settings, IMoneyFormatter money)
    {
        _settings = settings;
        _money = money;
    }

    // ---------------------------------------------------------------------------------------------
    // Settings-backed values
    // ---------------------------------------------------------------------------------------------

    private SiteSettingsModel S => _settings.Current;
    private static string Lang => SiteBrand.Language();
    private static string T(string en, string bn) => Bilingual.Pick(Lang, en, bn);
    private string SiteName => SiteBrand.Name(S, Lang);
    private string BaseUrl => SiteBrand.BaseUrl(S);
    private string DefaultDescription => S.Seo.Description.Get(Lang);
    private string DefaultKeywords => S.Seo.Keywords;
    private string Abs(string? pathOrUrl) => SiteBrand.Absolute(S, pathOrUrl);
    private string Money(decimal amount) => _money.Format(amount, Lang);

    private string DefaultImage
    {
        get
        {
            var path = new[] { S.Seo.OgImage, S.Branding.HeroImage, S.Branding.LogoLight }.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p));
            return Abs(path);
        }
    }

    private string ImageOrDefault(string? path) => string.IsNullOrEmpty(path) ? DefaultImage : Abs(path);

    private string Locale => Lang == "bn" ? "bn-BD" : "en-BD";

    private string[] SameAs => S.Social.Select(s => s.Url).ToArray();

    private object? Geo =>
        double.TryParse(S.Contact.MapLatitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
        && double.TryParse(S.Contact.MapLongitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lng)
            ? new { type = "GeoCoordinates", latitude = lat, longitude = lng }
            : null;

    private SeoData NewSeo() => new()
    {
        Author = SiteName,
        Language = Lang,
        Region = CountryCode,
        TwitterSite = S.Seo.TwitterHandle
    };

    // ---------------------------------------------------------------------------------------------
    // Page meta
    // ---------------------------------------------------------------------------------------------

    public SeoData GetDefaultSeo()
    {
        var title = S.Seo.Title.Get(Lang);
        if (string.IsNullOrWhiteSpace(title)) title = SiteName;
        var seo = NewSeo();
        seo.Title = title;
        seo.Description = DefaultDescription;
        seo.Keywords = DefaultKeywords;
        seo.CanonicalUrl = BaseUrl;
        seo.OgTitle = title;
        seo.OgDescription = DefaultDescription;
        seo.OgImage = DefaultImage;
        seo.OgType = "website";
        seo.OgUrl = BaseUrl;
        seo.TwitterCard = "summary_large_image";
        seo.TwitterTitle = title;
        seo.TwitterDescription = DefaultDescription;
        seo.TwitterImage = DefaultImage;
        return seo;
    }

    public SeoData GetPageSeo(string? title, string? description, string path, string? image = null)
    {
        var seo = GetDefaultSeo();

        // Homepage keeps the default; every other page gets its own canonical (path only, so
        // filter/sort query strings collapse onto the listing page instead of competing with it).
        if (string.IsNullOrEmpty(path) || path == "/") return seo;

        var url = $"{BaseUrl}{path.TrimEnd('/')}";
        seo.CanonicalUrl = url;
        seo.OgUrl = url;

        if (!string.IsNullOrWhiteSpace(title))
        {
            var fullTitle = $"{title.Trim()} | {SiteName}";
            seo.Title = fullTitle;
            seo.OgTitle = fullTitle;
            seo.TwitterTitle = fullTitle;
        }

        var desc = TruncateText(description, 160);
        if (!string.IsNullOrWhiteSpace(desc))
        {
            seo.Description = desc;
            seo.OgDescription = desc;
            seo.TwitterDescription = desc;
        }

        if (!string.IsNullOrWhiteSpace(image))
        {
            var abs = Abs(image);
            seo.OgImage = abs;
            seo.TwitterImage = abs;
        }

        return seo;
    }

    public SeoData GetPropertySeo(PropertySeoInput property)
    {
        var location = string.Join(", ", new[] { property.City, property.State }.Where(s => !string.IsNullOrEmpty(s)));
        var priceFormatted = Money(property.Price);

        var title = T($"{property.Title} | {property.PropertyType} in {location}", $"{property.Title} | {location}-এ {property.PropertyType}");
        // Category names already read "For Sale" / "For Rent"; only add "for" when the name lacks it
        // (the old template produced "apartment for for sale").
        var category = property.Category?.Trim().ToLower() ?? "";
        var purpose = category.StartsWith("for ") ? category : $"for {category}";
        var description = T(
            $"{property.Bedrooms} bed, {property.Bathrooms} bath {property.PropertyType?.ToLower()} {purpose} in {location}. {priceFormatted}. {TruncateText(property.Description, 120)}",
            $"{property.Bedrooms} বেড, {property.Bathrooms} বাথ {property.PropertyType} {location}-এ ({property.Category}). {priceFormatted}। {TruncateText(property.Description, 120)}");

        var keywords = $"{property.PropertyType}, {location}, {property.Category}, {property.Bedrooms} bedroom, {property.Title}, {DefaultKeywords}";

        var image = ImageOrDefault(property.FeaturedImage);
        var url = Abs(Common.PropertyUrl.For(property.Id, property.Slug));

        var seo = NewSeo();
        seo.Title = title;
        seo.Description = description;
        seo.Keywords = keywords;
        seo.CanonicalUrl = url;
        seo.OgTitle = title;
        seo.OgDescription = description;
        seo.OgImage = image;
        seo.OgType = "product";
        seo.OgUrl = url;
        seo.TwitterCard = "summary_large_image";
        seo.TwitterTitle = title;
        seo.TwitterDescription = description;
        seo.TwitterImage = image;
        seo.Author = property.AgentName ?? SiteName;
        return seo;
    }

    public SeoData GetAgentSeo(AgentSeoInput agent)
    {
        var title = $"{agent.Name} - {T("Real Estate Agent", "রিয়েল এস্টেট এজেন্ট")} | {SiteName}";
        var description = TruncateText(agent.Description, 160) ?? T(
            $"{agent.Name} is a professional real estate agent at {SiteName}. Contact for property buying, selling, and rental services.",
            $"{agent.Name} {SiteName}-এর একজন পেশাদার রিয়েল এস্টেট এজেন্ট। প্রপার্টি কেনা, বেচা ও ভাড়ার জন্য যোগাযোগ করুন।");

        var image = ImageOrDefault(agent.Photo);
        var url = $"{BaseUrl}/Agents/Details/{agent.Id}";

        var seo = NewSeo();
        seo.Title = title;
        seo.Description = description;
        seo.Keywords = $"{agent.Name}, {T("real estate agent", "রিয়েল এস্টেট এজেন্ট")}, {SiteName}";
        seo.CanonicalUrl = url;
        seo.OgTitle = title;
        seo.OgDescription = description;
        seo.OgImage = image;
        seo.OgType = "profile";
        seo.OgUrl = url;
        seo.TwitterCard = "summary";
        seo.TwitterTitle = title;
        seo.TwitterDescription = description;
        seo.TwitterImage = image;
        return seo;
    }

    public SeoData GetBlogSeo(BlogSeoInput blog)
    {
        var title = $"{blog.Title} | {SiteName} {T("Blog", "ব্লগ")}";
        var description = TruncateText(blog.Excerpt ?? blog.Content, 160) ?? DefaultDescription;

        var image = ImageOrDefault(blog.FeaturedImage);
        var url = $"{BaseUrl}/Blog/Details/{blog.Slug}";

        var seo = NewSeo();
        seo.Title = title;
        seo.Description = description;
        seo.Keywords = $"{blog.Category}, {blog.Title}, {DefaultKeywords}";
        seo.CanonicalUrl = url;
        seo.OgTitle = title;
        seo.OgDescription = description;
        seo.OgImage = image;
        seo.OgType = "article";
        seo.OgUrl = url;
        seo.TwitterCard = "summary_large_image";
        seo.TwitterTitle = title;
        seo.TwitterDescription = description;
        seo.TwitterImage = image;
        seo.Author = blog.Author ?? SiteName;
        return seo;
    }

    public SeoData GetPageSeo(string title, string? description = null, string? image = null)
    {
        var fullTitle = $"{title} | {SiteName}";
        var desc = description ?? DefaultDescription;
        var img = ImageOrDefault(image);

        var seo = NewSeo();
        seo.Title = fullTitle;
        seo.Description = desc;
        seo.Keywords = DefaultKeywords;
        seo.OgTitle = fullTitle;
        seo.OgDescription = desc;
        seo.OgImage = img;
        seo.OgType = "website";
        seo.TwitterCard = "summary_large_image";
        seo.TwitterTitle = fullTitle;
        seo.TwitterDescription = desc;
        seo.TwitterImage = img;
        return seo;
    }

    public SeoData GetProjectSeo(ProjectSeoInput project)
    {
        var title = $"{project.Name} | {T("Real Estate Project by", "রিয়েল এস্টেট প্রকল্প:")} {project.Developer ?? SiteName}";
        var starting = project.StartingPrice.HasValue ? Money(project.StartingPrice.Value) : "";
        var description = TruncateText(project.Description, 160) ?? T(
            $"Discover {project.Name} - a premium real estate project in {project.Location}. {(starting.Length > 0 ? $"Starting from {starting}. " : "")}{project.Status} status.",
            $"{project.Name} আবিষ্কার করুন - {project.Location}-এর একটি প্রিমিয়াম রিয়েল এস্টেট প্রকল্প। {(starting.Length > 0 ? $"শুরু {starting} থেকে। " : "")}{project.Status}।");

        var image = ImageOrDefault(project.FeaturedImage);
        var url = $"{BaseUrl}/Project/Details/{project.Id}";

        var seo = NewSeo();
        seo.Title = title;
        seo.Description = description;
        seo.Keywords = $"{project.Name}, {project.Developer}, {project.Location}, {DefaultKeywords}";
        seo.CanonicalUrl = url;
        seo.OgTitle = title;
        seo.OgDescription = description;
        seo.OgImage = image;
        seo.OgType = "product";
        seo.OgUrl = url;
        seo.TwitterCard = "summary_large_image";
        seo.TwitterTitle = title;
        seo.TwitterDescription = description;
        seo.TwitterImage = image;
        seo.Author = project.Developer ?? SiteName;
        return seo;
    }

    // ---------------------------------------------------------------------------------------------
    // schema.org JSON-LD
    // ---------------------------------------------------------------------------------------------

    public string GeneratePropertySchema(PropertySchemaInput property)
    {
        var schema = new
        {
            context = "https://schema.org",
            type = "RealEstateListing",
            name = property.Title,
            description = TruncateText(property.Description, 500),
            url = property.Url,
            image = !string.IsNullOrEmpty(property.FeaturedImage) ? Abs(property.FeaturedImage) : null,
            datePosted = DateTime.UtcNow.ToString("yyyy-MM-dd"),
            offers = new
            {
                type = "Offer",
                price = property.Price,
                priceCurrency = S.Currency.Code,
                availability = "https://schema.org/InStock"
            },
            address = new
            {
                type = "PostalAddress",
                streetAddress = property.Address,
                addressLocality = property.City,
                addressRegion = property.State,
                addressCountry = CountryCode
            },
            geo = property.Latitude.HasValue && property.Longitude.HasValue ? new
            {
                type = "GeoCoordinates",
                latitude = property.Latitude,
                longitude = property.Longitude
            } : null,
            numberOfRooms = property.Bedrooms,
            numberOfBathroomsTotal = property.Bathrooms,
            floorSize = property.Area.HasValue ? new
            {
                type = "QuantitativeValue",
                value = property.Area,
                unitText = property.AreaUnit ?? "sq ft"
            } : null
        };

        return JsonSerializer.Serialize(schema, JsonLdSkipNulls);
    }

    public string GenerateOrganizationSchema()
    {
        var c = S.Contact;
        var schema = new
        {
            context = "https://schema.org",
            type = "RealEstateAgent",
            name = SiteName,
            url = BaseUrl,
            logo = Abs(S.Branding.LogoLight),
            description = DefaultDescription,
            telephone = string.IsNullOrWhiteSpace(c.Phone) ? null : c.Phone,
            email = string.IsNullOrWhiteSpace(c.Email) ? null : c.Email,
            address = string.IsNullOrWhiteSpace(c.Address.En) ? null : new
            {
                type = "PostalAddress",
                streetAddress = c.Address.Get(Lang),
                addressCountry = CountryCode
            },
            geo = Geo,
            sameAs = SameAs,
            openingHours = string.IsNullOrWhiteSpace(c.OfficeHours.Get(Lang)) ? null : c.OfficeHours.Get(Lang)
        };

        return JsonSerializer.Serialize(schema, JsonLdSkipNulls);
    }

    public string GenerateLocalBusinessSchema()
    {
        var c = S.Contact;
        var schema = new
        {
            context = "https://schema.org",
            type = "LocalBusiness",
            id = $"{BaseUrl}/#organization",
            name = SiteName,
            alternateName = S.Branding.SiteName.En == SiteName ? S.Branding.SiteName.Bn : S.Branding.SiteName.En,
            url = BaseUrl,
            logo = Abs(S.Branding.LogoLight),
            image = DefaultImage,
            description = DefaultDescription,
            telephone = string.IsNullOrWhiteSpace(c.Phone) ? null : c.Phone,
            email = string.IsNullOrWhiteSpace(c.Email) ? null : c.Email,
            address = string.IsNullOrWhiteSpace(c.Address.En) ? null : new
            {
                type = "PostalAddress",
                streetAddress = c.Address.Get(Lang),
                addressCountry = CountryCode
            },
            geo = Geo,
            hasMap = string.IsNullOrWhiteSpace(c.MapLatitude) || string.IsNullOrWhiteSpace(c.MapLongitude)
                ? null
                : $"https://maps.google.com/?q={Uri.EscapeDataString(c.MapLatitude)},{Uri.EscapeDataString(c.MapLongitude)}",
            openingHours = string.IsNullOrWhiteSpace(c.OfficeHours.Get(Lang)) ? null : c.OfficeHours.Get(Lang),
            sameAs = SameAs,
            potentialAction = new
            {
                type = "SearchAction",
                target = $"{BaseUrl}/Property?keyword={{search_term_string}}",
                query_input = "required name=search_term_string"
            }
        };

        return JsonSerializer.Serialize(schema, JsonLdSkipNulls);
    }

    public string GenerateWebSiteSchema()
    {
        var schema = new
        {
            context = "https://schema.org",
            type = "WebSite",
            id = $"{BaseUrl}/#website",
            name = SiteName,
            alternateName = S.Branding.SiteName.En == SiteName ? S.Branding.SiteName.Bn : S.Branding.SiteName.En,
            url = BaseUrl,
            description = DefaultDescription,
            publisher = new
            {
                id = $"{BaseUrl}/#organization"
            },
            potentialAction = new[]
            {
                new
                {
                    type = "SearchAction",
                    target = new
                    {
                        type = "EntryPoint",
                        urlTemplate = $"{BaseUrl}/Property?keyword={{search_term_string}}"
                    },
                    query_input = "required name=search_term_string"
                }
            },
            inLanguage = Locale
        };

        return JsonSerializer.Serialize(schema, JsonLdSkipNulls);
    }

    public string GenerateBreadcrumbSchema(List<BreadcrumbItem> items)
    {
        var itemListElement = items.Select((item, index) => new
        {
            type = "ListItem",
            position = index + 1,
            name = item.Name,
            item = Abs(item.Url)
        }).ToList();

        var schema = new
        {
            context = "https://schema.org",
            type = "BreadcrumbList",
            itemListElement
        };

        return JsonSerializer.Serialize(schema, JsonLd);
    }

    public string GenerateArticleSchema(BlogSeoInput blog)
    {
        var schema = new
        {
            context = "https://schema.org",
            type = "Article",
            headline = blog.Title,
            description = TruncateText(blog.Excerpt ?? blog.Content, 200),
            image = !string.IsNullOrEmpty(blog.FeaturedImage) ? Abs(blog.FeaturedImage) : null,
            author = new
            {
                type = "Person",
                name = blog.Author ?? SiteName
            },
            publisher = new
            {
                type = "Organization",
                name = SiteName,
                logo = new
                {
                    type = "ImageObject",
                    url = Abs(S.Branding.LogoLight)
                }
            },
            datePublished = blog.PublishedAt?.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            dateModified = blog.ModifiedAt?.ToString("yyyy-MM-ddTHH:mm:ssZ") ?? blog.PublishedAt?.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            mainEntityOfPage = new
            {
                type = "WebPage",
                id = $"{BaseUrl}/Blog/Details/{blog.Slug}"
            }
        };

        return JsonSerializer.Serialize(schema, JsonLdSkipNulls);
    }

    public string GenerateFAQSchema(List<FAQSchemaItem> faqs)
    {
        if (faqs == null || !faqs.Any())
            return string.Empty;

        var mainEntity = faqs.Select(faq => new
        {
            type = "Question",
            name = faq.Question,
            acceptedAnswer = new
            {
                type = "Answer",
                text = StripHtml(faq.Answer)
            }
        }).ToList();

        var schema = new
        {
            context = "https://schema.org",
            type = "FAQPage",
            mainEntity
        };

        return JsonSerializer.Serialize(schema, JsonLd);
    }

    public string GenerateProjectSchema(ProjectSchemaInput project)
    {
        var schema = new
        {
            context = "https://schema.org",
            type = "RealEstateAgent",
            name = project.Name,
            description = TruncateText(project.Description, 500),
            url = project.Url,
            image = !string.IsNullOrEmpty(project.FeaturedImage) ? Abs(project.FeaturedImage) : null,
            address = new
            {
                type = "PostalAddress",
                addressLocality = project.Location,
                addressCountry = CountryCode
            },
            geo = project.Latitude.HasValue && project.Longitude.HasValue ? new
            {
                type = "GeoCoordinates",
                latitude = project.Latitude,
                longitude = project.Longitude
            } : null,
            offers = project.StartingPrice.HasValue ? new
            {
                type = "Offer",
                price = project.StartingPrice,
                priceCurrency = S.Currency.Code,
                availability = project.Status == "Completed" ? "https://schema.org/InStock" : "https://schema.org/PreOrder"
            } : null,
            additionalProperty = new (string Name, object? Value)[]
            {
                ("Developer", project.Developer),
                ("Status", project.Status),
                ("Total Units", project.TotalUnits),
                ("Expected Completion", project.CompletionDate?.ToString("yyyy-MM-dd"))
            }.Where(p => p.Value != null).Select(p => new { type = "PropertyValue", name = p.Name, value = p.Value }).ToArray()
        };

        return JsonSerializer.Serialize(schema, JsonLdSkipNulls);
    }

    public string GeneratePersonSchema(AgentSeoInput agent)
    {
        var schema = new
        {
            context = "https://schema.org",
            type = "Person",
            id = $"{BaseUrl}/Agents/Details/{agent.Id}",
            name = agent.Name,
            description = TruncateText(agent.Description, 300),
            image = !string.IsNullOrEmpty(agent.Photo) ? Abs(agent.Photo) : null,
            telephone = agent.Phone,
            email = agent.Email,
            url = $"{BaseUrl}/Agents/Details/{agent.Id}",
            jobTitle = "Real Estate Agent",
            worksFor = new
            {
                type = "RealEstateAgent",
                name = SiteName,
                url = BaseUrl
            },
            sameAs = new List<string>()
        };

        return JsonSerializer.Serialize(schema, JsonLdSkipNulls);
    }

    public string GenerateAggregateRatingSchema(string itemName, double ratingValue, int reviewCount)
    {
        var schema = new
        {
            context = "https://schema.org",
            type = "AggregateRating",
            itemReviewed = new
            {
                type = "RealEstateAgent",
                name = itemName
            },
            ratingValue = ratingValue,
            bestRating = 5,
            worstRating = 1,
            ratingCount = reviewCount
        };

        return JsonSerializer.Serialize(schema, JsonLd);
    }

    public string GenerateCollectionPageSchema(string name, string description, int numberOfItems)
    {
        var schema = new
        {
            context = "https://schema.org",
            type = "CollectionPage",
            name = name,
            description = description,
            numberOfItems = numberOfItems,
            provider = new
            {
                type = "RealEstateAgent",
                name = SiteName,
                url = BaseUrl
            },
            mainEntity = new
            {
                type = "ItemList",
                numberOfItems = numberOfItems,
                itemListOrder = "https://schema.org/ItemListOrderDescending"
            }
        };

        return JsonSerializer.Serialize(schema, JsonLd);
    }

    // ---------------------------------------------------------------------------------------------

    private static string StripHtml(string? html)
    {
        if (string.IsNullOrEmpty(html)) return string.Empty;
        return System.Text.RegularExpressions.Regex.Replace(html, "<[^>]*>", " ")
            .Replace("&nbsp;", " ")
            .Replace("&amp;", "&")
            .Replace("&lt;", "<")
            .Replace("&gt;", ">")
            .Replace("  ", " ")
            .Trim();
    }

    private static string? TruncateText(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text)) return null;

        // Remove HTML tags
        var plainText = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]*>", " ");
        plainText = System.Text.RegularExpressions.Regex.Replace(plainText, @"\s+", " ").Trim();

        if (plainText.Length <= maxLength) return plainText;

        return plainText.Substring(0, maxLength - 3).TrimEnd() + "...";
    }
}
