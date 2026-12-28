namespace Bam.Catalog.Onboarding;

/// <summary>Answers "whose host is this?" for the site host and for Caddy's certificate check.</summary>
public interface IHostDirectory
{
    /// <summary>
    /// Finds a host that counts: verified, and its organization's stored listing answer is listed. One exact host;
    /// there is no list call.
    /// </summary>
    /// <param name="host">The host name, in any case, with or without a trailing dot.</param>
    /// <returns>The host, or null when it's unknown or not verified.</returns>
    HostData? Find(string host);
}

/// <summary>Reads and writes customer host entries, verified or not. Only onboarding writes through it.</summary>
public interface IHostStore
{
    /// <summary>Finds a host entry, verified or not.</summary>
    /// <param name="host">The host name.</param>
    /// <returns>The entry, or null.</returns>
    HostData? Find(string host);

    /// <summary>Adds a host entry. The store refuses a host name that's already held.</summary>
    /// <param name="host">The entry.</param>
    /// <returns>The saved entry.</returns>
    /// <exception cref="InvalidOperationException">The store refused it.</exception>
    HostData Add(HostData host);

    /// <summary>Removes a host entry.</summary>
    /// <param name="host">The host name.</param>
    /// <returns>Whether one was removed.</returns>
    bool Remove(string host);
}
