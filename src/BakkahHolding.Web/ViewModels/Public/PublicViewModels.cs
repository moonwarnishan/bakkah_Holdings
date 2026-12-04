namespace BakkahHolding.Web.ViewModels;

/// <summary>Breadcrumb entry for public pages. A null <see cref="Url"/> marks the current page.</summary>
public sealed record Crumb(string Text, string? Url = null);

/// <summary>Model of Components/_PageHeader (title band with breadcrumbs).</summary>
public sealed record PageHeaderModel(string Title, IReadOnlyList<Crumb> Crumbs, string? Eyebrow = null, string? Lead = null);

/// <summary>Model of Components/_SectionHeader (eyebrow + heading + lead).</summary>
public sealed record SectionHeaderModel(string Eyebrow, string Title, string? Lead = null, bool Center = false);

/// <summary>Model of Components/_CtaSection (dark call-to-action band).</summary>
public sealed record CtaModel(string Title, string Text, string ButtonText, string Url = "/Contact", string Icon = "bi-telephone");

/// <summary>One figure of Components/_Stats.</summary>
public sealed record StatItem(string Value, string Label);

/// <summary>Model of the property details Book / Rent action partials (_PropertyBookAction, _PropertyRentAction). CanAct = the listing can be booked (sale) or rented (rent) right now.</summary>
public sealed record PropertyActionModel(BakkahHolding.Domain.Entities.Property Property, bool IsRent, bool CanAct);
