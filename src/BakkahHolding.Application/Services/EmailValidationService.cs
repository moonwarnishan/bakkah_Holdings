namespace BakkahHolding.Application.Services;

public interface IEmailValidationService
{
    bool IsDisposableEmail(string email);
    bool IsValidEmailFormat(string email);
}

public class EmailValidationService : IEmailValidationService
{
    // List of known disposable/temporary email domains
    private static readonly HashSet<string> DisposableEmailDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        // Common disposable email services
        "yopmail.com", "yopmail.fr", "yopmail.net",
        "tempmail.com", "temp-mail.org", "tempmail.net",
        "guerrillamail.com", "guerrillamail.org", "guerrillamail.net", "guerrillamail.biz",
        "sharklasers.com", "guerrillamailblock.com", "pokemail.net",
        "mailinator.com", "mailinator.net", "mailinator2.com",
        "10minutemail.com", "10minutemail.net",
        "throwaway.email", "throwawaymail.com",
        "fakeinbox.com", "fakemailgenerator.com",
        "getnada.com", "nada.email",
        "maildrop.cc", "mailnesia.com",
        "trashmail.com", "trashmail.net", "trashmail.org",
        "dispostable.com", "disposableemailaddresses.com",
        "emailondeck.com", "emailsensei.com",
        "tempail.com", "tempr.email", "tempmailaddress.com",
        "getairmail.com", "mohmal.com",
        "mytrashmail.com", "mailsac.com",
        "spamgourmet.com", "spamfree24.org",
        "mintemail.com", "anonbox.net",
        "mailcatch.com", "mailslurp.com",
        "tempinbox.com", "tmpmail.org", "tmpmail.net",
        "burnermail.io", "33mail.com",
        "jetable.org", "discard.email",
        "mailnull.com", "dodgeit.com",
        "spam4.me", "anonymbox.net",
        "incognitomail.com", "incognitomail.org",
        "mailexpire.com", "deadaddress.com",
        "tempomail.fr", "spambox.us",
        "mailforspam.com", "spamherelots.com",
        "devnullmail.com", "letthemeatspam.com",
        "thisisnotmyrealemail.com", "mailmetrash.com",
        "thankyou2010.com", "trollproject.com",
        "uggsrock.com", "veryrealemail.com",
        "mailfence.com",
        "cock.li", "getbackinthe.kitchen",
        "binkmail.com", "bobmail.info",
        "chammy.info", "spamarrest.com",
        "spamcowboy.com", "spamcowboy.net",
        "spamcowboy.org", "spamkill.info",
        "mailzilla.com", "mailzilla.org",
        "sneakemail.com", "sofort-mail.de",
        "spamex.com", "spamfree.eu",
        "spamspot.com", "emailthe.net",
        "emz.net", "fakedemail.com",
        "fastacura.com", "fastchevy.com",
        "fastchrysler.com", "fastkawasaki.com",
        "fastmazda.com", "fastmitsubishi.com",
        "fastnissan.com", "fastsubaru.com",
        "fastsuzuki.com", "fasttoyota.com",
        "fastyamaha.com", "anonymail.dk",
        "anonymized.org", "ant.lc",

        // Fake/placeholder/test domains
        "example.com", "example.net", "example.org",
        "test.com", "test.net", "test.org",
        "fake.com", "fake.net", "fake.org",
        "noreply.com", "no-reply.com",
        "domain.com", "email.com", "mail.com",
        "invalid.com", "invalid.net",
        "placeholder.com", "sample.com",
        "dummy.com", "foobar.com", "foo.com", "bar.com",
        "abc.com", "xyz.com", "aaa.com",
        "asdf.com", "qwerty.com",
        "localhost.com", "test123.com",
        "testing.com", "noemail.com", "noemail.net",
        "notreal.com", "notanemail.com",
        "nowhere.com", "nomail.com",
        "tempinbox.net", "inboxbear.com",
        "sharklasers.com", "guerrillamail.info",
        "spam.la", "spamgourmet.net",
        "getonemail.com", "filzmail.com",
        "owlpic.com", "dispostable.net"
    };

    public bool IsDisposableEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
            return true;

        var parts = email.Split('@');
        if (parts.Length != 2)
            return true;

        var domain = parts[1].ToLowerInvariant();

        // Check if domain is in our disposable list
        if (DisposableEmailDomains.Contains(domain))
            return true;

        // Check for subdomains of disposable domains
        foreach (var disposableDomain in DisposableEmailDomains)
        {
            if (domain.EndsWith("." + disposableDomain))
                return true;
        }

        return false;
    }

    public bool IsValidEmailFormat(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
            return false;

        try
        {
            var addr = new System.Net.Mail.MailAddress(email);
            return addr.Address == email;
        }
        catch
        {
            return false;
        }
    }
}
