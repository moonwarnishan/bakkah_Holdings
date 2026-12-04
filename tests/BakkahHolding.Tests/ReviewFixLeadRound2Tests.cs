using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;

namespace BakkahHolding.Tests;

public class ReviewFix2NormalizerTests
{
    [Theory]
    [InlineData("1.71234568E+9")]
    [InlineData("8801012345678")]
    [InlineData("abc")]
    public void Garbage_is_not_a_phone_key(string input) => Assert.Null(LeadNormalizer.NormalizePhone(input));

    [Theory]
    [InlineData("01712345678 ext 12", "8801712345678")]
    [InlineData("01712345678 x12", "8801712345678")]
    [InlineData("০১৭১২৩৪৫৬৭৮", "8801712345678")]
    [InlineData("۰۱۷۱۲۳۴۵۶۷۸", "8801712345678")]
    [InlineData("０１７１２３４５６７８", "8801712345678")]
    [InlineData("+880 1712 345678", "8801712345678")]
    public void Extensions_are_cut_and_all_unicode_digits_map(string input, string expected) =>
        Assert.Equal(expected, LeadNormalizer.NormalizePhone(input));
}

public class ReviewFix2DedupeTests : IClassFixture<LT1Fixture>
{
    private readonly LT1Fixture _fx;
    public ReviewFix2DedupeTests(LT1Fixture fx) => _fx = fx;

    [Fact]
    public async Task A_phone_learned_by_a_merge_matches_the_same_lead_later()
    {
        var email = LT1Fixture.NewEmail();
        var phone = LT1Fixture.NewLocalPhone();
        var first = await _fx.SubmitAsync(LT1Fixture.Sub(email: email));
        var second = await _fx.SubmitAsync(LT1Fixture.Sub(email: email, phone: phone));
        var third = await _fx.SubmitAsync(LT1Fixture.Sub(phone: phone));
        Assert.Equal(first.LeadId, second.LeadId);
        Assert.Equal(first.LeadId, third.LeadId);
        Assert.Single(await _fx.LeadsByKeysAsync(phone, email));
    }

    [Fact]
    public async Task A_second_phone_is_kept_as_the_searchable_alternate()
    {
        var phone1 = LT1Fixture.NewLocalPhone();
        var phone2 = LT1Fixture.NewLocalPhone();
        var email = LT1Fixture.NewEmail();
        var first = await _fx.SubmitAsync(LT1Fixture.Sub(phone: phone1, email: email));
        await _fx.SubmitAsync(LT1Fixture.Sub(phone: phone2, email: email));
        var later = await _fx.SubmitAsync(LT1Fixture.Sub(phone: phone2));
        Assert.Equal(first.LeadId, later.LeadId);
    }

    [Fact]
    public async Task A_primary_with_merged_leads_cannot_be_deleted()
    {
        var a = await _fx.SubmitAsync(LT1Fixture.Sub(phone: LT1Fixture.NewLocalPhone()));
        var b = await _fx.SubmitAsync(LT1Fixture.Sub(phone: LT1Fixture.NewLocalPhone()));
        var scope = LeadScope.All("lt1");
        Assert.True((await _fx.RunAsync(sp => sp.GetRequiredService<ILeadDuplicateService>().MergeAsync(a.LeadId!.Value, b.LeadId!.Value, scope, "lt1"))).Success);
        var del = await _fx.RunAsync(sp => sp.GetRequiredService<ILeadService>().DeleteAsync(a.LeadId!.Value, scope, "lt1"));
        Assert.False(del.Success);
    }
}

/// <summary>Source-level guards for the controller rules fixed in review round 2.</summary>
public class ReviewFix2ControllerGuardTests
{
    private static string Src(string rel)
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "BakkahHolding.slnx"))) dir = Path.GetDirectoryName(dir);
        return File.ReadAllText(Path.Combine(dir!, "src", "BakkahHolding.Web", rel));
    }

    [Fact]
    public void Conversion_needs_the_target_module_permission_too()
    {
        var s = Src("Areas/Admin/Controllers/LeadConversionController.cs");
        Assert.Contains("Permissions.Bookings.Manage", s);
        Assert.Contains("Permissions.Leases.Manage", s);
        Assert.Contains("Permissions.Services.Requests", s);
    }

    [Fact]
    public void Ai_extract_and_translate_need_a_lead_permission()
    {
        var s = Src("Areas/Admin/Controllers/AiAssistController.cs");
        Assert.Contains("Permissions.Leads.Create", s);
        Assert.Contains("Permissions.Leads.ViewAll", s);
    }

    [Fact]
    public void Quick_add_result_does_not_reveal_the_outcome()
    {
        var s = Src("Areas/Admin/Views/LeadQuickAdd/Result.cshtml");
        Assert.DoesNotContain("Model.ReferenceNo", s);
        Assert.DoesNotContain("Model.Outcome", s);
    }

    [Fact]
    public void Ai_run_log_hides_stored_text_without_view_all()
    {
        var s = Src("Areas/Admin/Views/AiSettings/Runs.cshtml");
        Assert.Contains("canViewStored", s);
    }
}
