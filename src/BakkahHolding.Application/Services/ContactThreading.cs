using System.Text.RegularExpressions;

namespace BakkahHolding.Application.Services;

/// <summary>
/// How a contact conversation is recognised in email: every reply we send carries a Message-ID of
/// the form <c>bhl-contact-{contactId}-{random}@{our domain}</c> and a <c>[Ref #C{contactId}]</c>
/// subject tag. Mail clients copy the Message-ID into In-Reply-To/References and keep the subject,
/// so either one identifies the contact message an incoming email answers.
/// </summary>
public static class ContactThreading
{
    private static readonly Regex MessageIdPattern = new(@"bhl-contact-(\d+)-", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SubjectPattern = new(@"\[Ref #C(\d+)\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string SubjectTag(int contactId) => $"[Ref #C{contactId}]";

    /// <summary>A Message-ID without angle brackets (MimeKit adds them).</summary>
    public static string NewMessageId(int contactId, string fromEmail)
    {
        var at = fromEmail.LastIndexOf('@');
        var domain = at >= 0 && at < fromEmail.Length - 1 ? fromEmail[(at + 1)..] : (Uri.TryCreate(SettingsCms.SiteBrand.DefaultBaseUrl(), UriKind.Absolute, out var site) ? site.Host : "localhost");
        return $"bhl-contact-{contactId}-{Guid.NewGuid():N}@{domain}";
    }

    public static int? FindContactId(IEnumerable<string?> referencedMessageIds, string? subject)
    {
        foreach (var id in referencedMessageIds)
        {
            if (id == null) continue;
            var match = MessageIdPattern.Match(id);
            if (match.Success && int.TryParse(match.Groups[1].Value, out var contactId)) return contactId;
        }

        if (subject != null)
        {
            var match = SubjectPattern.Match(subject);
            if (match.Success && int.TryParse(match.Groups[1].Value, out var contactId)) return contactId;
        }

        return null;
    }
}
