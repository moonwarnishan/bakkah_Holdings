using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Application.Services;

/// <summary>
/// Stores the SMTP / IMAP passwords encrypted (Data Protection via <see cref="ISecretProtector"/>), marked with a
/// prefix so legacy plain-text values can still be read and migrated transparently.
/// </summary>
public static class MailSecretCodec
{
    public const string Prefix = "enc:v1:";

    public static bool IsEncrypted(string? stored) =>
        !string.IsNullOrEmpty(stored) && stored.StartsWith(Prefix, StringComparison.Ordinal);

    public static string Encrypt(ISecretProtector protector, string plain) => Prefix + protector.Protect(plain);

    /// <summary>Plain text of a stored value: decrypts prefixed values, returns legacy plain text unchanged.
    /// Null when empty or when an encrypted value cannot be decrypted (lost key / no protector).</summary>
    public static string? Reveal(ISecretProtector? protector, string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return null;
        if (!IsEncrypted(stored)) return stored;
        return protector?.Unprotect(stored[Prefix.Length..]);
    }

    /// <summary>Encrypts a legacy plain-text password row in place (no-op when absent, empty or already encrypted).
    /// Returns true when a row was migrated. Never throws: a failed migration just leaves the old value.</summary>
    public static async Task<bool> MigrateAsync(IUnitOfWork unitOfWork, ISecretProtector protector, string key)
    {
        try
        {
            var row = await unitOfWork.Settings.FirstOrDefaultAsync(s => s.Key == key);
            if (row == null || string.IsNullOrEmpty(row.Value) || IsEncrypted(row.Value)) return false;
            row.Value = Encrypt(protector, row.Value);
            await unitOfWork.Settings.UpdateAsync(row);
            await unitOfWork.SaveChangesAsync();
            return true;
        }
        catch
        {
            return false;
        }
    }
}
