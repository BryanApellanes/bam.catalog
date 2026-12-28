using System.Security.Cryptography;

namespace Bam.Protocol.Claims;

// Local copy: delete this file when bam.protocol ships TenantIds in bam.protocol.data/Claims. The names, signatures and
// rule match it, so the swap is only the deletion (the two would clash in this namespace, which is the reminder).
/// <summary>
/// Tenant ids, as <see cref="INameClaims"/> requires them: a lowercase 26-character ULID. Each character comes from the
/// lowercase Crockford base32 alphabet <c>0123456789abcdefghjkmnpqrstvwxyz</c> (no i, l, o or u), and the first is
/// 0 to 7 so the value fits in 128 bits.
/// </summary>
public static class TenantIds
{
    private const string Alphabet = "0123456789abcdefghjkmnpqrstvwxyz";

    private const int Length = 26;

    /// <summary>
    /// A new tenant id: 48 bits of the current Unix time in milliseconds, then 80 bits from a cryptographic random
    /// source, in the lowercase alphabet. Never derived from a name.
    /// </summary>
    /// <returns>The id.</returns>
    public static string New()
    {
        ulong milliseconds = (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() & 0xFFFF_FFFF_FFFFUL;
        byte[] random = RandomNumberGenerator.GetBytes(10);
        UInt128 value = (UInt128)milliseconds << 80;
        for (int index = 0; index < random.Length; index++)
        {
            value |= (UInt128)random[index] << (8 * (random.Length - 1 - index));
        }
        char[] characters = new char[Length];
        for (int index = Length - 1; index >= 0; index--)
        {
            characters[index] = Alphabet[(int)(value & 31)];
            value >>= 5;
        }
        return new string(characters);
    }

    /// <summary>Whether <paramref name="tenantId"/> is a lowercase 26-character ULID. Uppercase is not.</summary>
    /// <param name="tenantId">The id.</param>
    /// <returns>True when it is.</returns>
    public static bool IsValid(string? tenantId)
    {
        if (tenantId is null || tenantId.Length != Length || tenantId[0] < '0' || tenantId[0] > '7')
        {
            return false;
        }
        foreach (char character in tenantId)
        {
            if (Alphabet.IndexOf(character) < 0)
            {
                return false;
            }
        }
        return true;
    }
}
