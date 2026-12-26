namespace Bam.Catalog;

/// <summary>
/// A name that is safe as one part of a host name, such as an organization's handle in <c>starbucks.whoiam.is</c>
/// (threeheadz-tracker#94). It holds lower-case letters, digits and hyphens, 1 to 63 characters, with no hyphen at
/// either end. A label with "--" in its third and fourth characters is refused: that slot marks an encoded
/// international name (<c>xn--</c>), which can hide look-alike letters. bam.protocol's <c>KeySetHandles</c> allows
/// names that aren't host-safe; only a name that gets a host must pass this.
/// </summary>
public readonly record struct HostLabel
{
    /// <summary>The longest label DNS allows.</summary>
    public const int MaximumLength = 63;

    private static readonly HashSet<string> Reserved = new HashSet<string>(StringComparer.Ordinal)
    {
        // Levels and our own host names.
        "dev", "test", "prod", "stage", "staging", "www", "api", "admin", "app", "apps", "static", "cdn", "assets",
        "media", "files", "docs", "status", "help", "support",
        // Mail and other services' names.
        "mail", "email", "smtp", "imap", "pop", "pop3", "mx", "webmail", "autodiscover", "autoconfig", "ns", "ns1",
        "ns2", "dns", "ftp", "sftp", "ssh", "vpn",
        // Names that would mislead someone signing in or paying. "id" and "identity" are in OrganizationOnly
        // instead: the design names id.starbucks.com as an application's host on a customer's own domain.
        "login", "logout", "signin", "signup", "auth", "oauth", "sso", "account", "accounts",
        "passkey", "passkeys", "security", "billing", "pay", "payment", "payments", "owner", "root", "system",
        "internal", "localhost",
    };

    // Fine for an application on a customer's own domain (id.starbucks.com), wrong for an organization on ours
    // (id.whoiam.is would look like our own sign-in).
    private static readonly HashSet<string> OrganizationOnly = new HashSet<string>(StringComparer.Ordinal) { "id", "identity" };

    private readonly string? _value;

    private HostLabel(string value) => _value = value;

    /// <summary>The label. Empty for <c>default(HostLabel)</c>, which is never a valid label.</summary>
    public string Value => _value ?? string.Empty;

    /// <summary>Whether this is a parsed label rather than <c>default(HostLabel)</c>.</summary>
    public bool IsValid => _value is not null;

    /// <summary>
    /// Whether the label is one of our own names (<see cref="ReservedNames"/>). A catalog reserves more:
    /// <see cref="CatalogRules.ReservedNames"/> adds every application handle and every domain's pages.
    /// </summary>
    public bool IsReserved => _value is not null && Reserved.Contains(_value);

    /// <summary>
    /// Whether an organization or brand may not take the label as its host: <see cref="IsReserved"/>, or one of
    /// <see cref="OrganizationReservedNames"/>.
    /// </summary>
    public bool IsReservedForOrganizations => IsReserved || (_value is not null && OrganizationOnly.Contains(_value));

    /// <summary>The names no organization, brand or application may take, whatever the catalog says.</summary>
    public static IReadOnlyCollection<string> ReservedNames => Reserved;

    /// <summary>
    /// The names an application may take on a customer's own domain but no organization or brand may take on ours,
    /// such as <c>id</c>.
    /// </summary>
    public static IReadOnlyCollection<string> OrganizationReservedNames => OrganizationOnly;

    /// <summary>Parses a label, refusing anything that isn't in the one allowed form. Nothing is lower-cased for you.</summary>
    /// <param name="text">The text.</param>
    /// <param name="label">The label when it parses; <c>default</c> otherwise.</param>
    /// <returns>Whether it parsed.</returns>
    public static bool TryParse(string? text, out HostLabel label)
    {
        label = default;
        if (!IsWellFormed(text))
        {
            return false;
        }
        label = new HostLabel(text!);
        return true;
    }

    /// <summary>Parses a label.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The label.</returns>
    /// <exception cref="ArgumentException">The text isn't a host label.</exception>
    public static HostLabel Parse(string? text) =>
        TryParse(text, out HostLabel label) ? label : throw new ArgumentException($"'{text}' is not a host label: use 1 to {MaximumLength} lower-case letters, digits and hyphens, with no hyphen at either end and no '--' in the third and fourth places.", nameof(text));

    /// <inheritdoc />
    public override string ToString() => Value;

    internal static bool IsWellFormed(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > MaximumLength || text[0] == '-' || text[^1] == '-')
        {
            return false;
        }
        if (text.Length >= 4 && text[2] == '-' && text[3] == '-')
        {
            return false;
        }
        foreach (char c in text)
        {
            if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
            {
                return false;
            }
        }
        return true;
    }
}
