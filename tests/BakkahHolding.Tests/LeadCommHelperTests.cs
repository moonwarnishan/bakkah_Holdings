using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;

namespace BakkahHolding.Tests;

/// <summary>LM4 pure helpers: lead email threading, email HTML safety and the scope filter shapes.</summary>
public class LeadCommHelperTests
{
    [Fact]
    public void Message_id_and_subject_tag_find_the_lead()
    {
        var id = LeadEmailThreading.NewMessageId(42, "sales@example.com");
        Assert.StartsWith("bhl-lead-42-", id);
        Assert.EndsWith("@example.com", id);
        Assert.Equal(42, LeadEmailThreading.FindLeadId(new string?[] { "<other@x>", "<" + id + ">" }, null));
        Assert.Equal(7, LeadEmailThreading.FindLeadId(Array.Empty<string?>(), "Re: Hello [Ref #L7]"));
        Assert.Null(LeadEmailThreading.FindLeadId(new string?[] { "<abc@x>" }, "Hello"));
    }

    [Fact]
    public void Tagged_subject_adds_the_tag_once_and_strips_line_breaks()
    {
        var once = LeadEmailThreading.TaggedSubject("Hello\r\nBcc: evil@example.com", 5);
        Assert.DoesNotContain('\n', once);
        Assert.DoesNotContain('\r', once);
        Assert.EndsWith("[Ref #L5]", once);
        Assert.Equal(once, LeadEmailThreading.TaggedSubject(once, 5));
    }

    [Fact]
    public void Sanitize_drops_scripts_attributes_and_unsafe_links()
    {
        var html = LeadEmailHtml.Sanitize("<p onclick=\"x()\">Hi<script>alert(1)</script></p><a href=\"javascript:alert(1)\">bad</a><a href=\"https://example.com/a?b=1&c=2\">ok</a><img src=x onerror=y>");
        Assert.DoesNotContain("script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onclick", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("href=\"https://example.com/a?b=1&amp;c=2\"", html);
    }

    [Fact]
    public void Plain_text_is_encoded_into_paragraphs()
    {
        var html = LeadEmailHtml.FromPlainText("Hello <b>x</b>\nline two\n\nSecond");
        Assert.Equal("<p>Hello &lt;b&gt;x&lt;/b&gt;<br>line two</p><p>Second</p>", html);
        Assert.Equal("Hello <b>x</b>\nline two\n\nSecond", LeadEmailHtml.ToPlainText(html));
    }

    [Fact]
    public void Team_scope_sees_own_team_members_and_team_leads_only()
    {
        var scope = new LeadScope(LeadScopeLevel.Team, "me", new[] { "mate" }, new[] { 3 });
        var mine = new BakkahHolding.Domain.Entities.Lead { OwnerUserId = "me" };
        var mates = new BakkahHolding.Domain.Entities.Lead { OwnerUserId = "mate" };
        var teamLead = new BakkahHolding.Domain.Entities.Lead { OwnerUserId = null, TeamId = 3 };
        var other = new BakkahHolding.Domain.Entities.Lead { OwnerUserId = "stranger", TeamId = 9 };

        Assert.True(LeadScopeFilter.CanAccess(mine, scope));
        Assert.True(LeadScopeFilter.CanAccess(mates, scope));
        Assert.True(LeadScopeFilter.CanAccess(teamLead, scope));
        Assert.False(LeadScopeFilter.CanAccess(other, scope));
        Assert.False(LeadScopeFilter.CanAccess(mine, LeadScope.None("me")));
    }
}
