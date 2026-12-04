using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Common;

/// <summary>Canonical public URL of a property: /property/{slug} (falls back to the numeric URL).</summary>
public static class PropertyUrl
{
    public static string For(Property property) => For(property.Id, property.Slug);

    public static string For(int id, string? slug) =>
        string.IsNullOrWhiteSpace(slug) ? $"/Property/Details/{id}" : $"/property/{Uri.EscapeDataString(slug)}";
}
