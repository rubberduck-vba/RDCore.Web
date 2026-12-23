namespace RDCore.Web.Runtime.Http;

/// <summary>
/// The options of RDWeb's HTTP client, the <c>HttpClient</c> module of the RDWeb library: the host binds them from its configuration section
/// <c>RDWeb:Http</c>.
/// </summary>
/// <remarks>
/// Only the host's configuration sets them (its <c>appsettings.json</c>, its environment variables, its command line). RD-VBA code reads none of them.
/// </remarks>
public sealed class RDWebHttpOptions
{
    /// <summary>
    /// How long a request may take, in milliseconds, unless the code sets its own timeout: 10000 by default. <c>0</c> leaves a request to the run's deadline.
    /// </summary>
    public int DefaultTimeoutMs { get; init; } = 10000;

    /// <summary>
    /// The size of a response's content, in bytes, after decompression, past which the call fails: 16 MB by default, and at most <see cref="int.MaxValue"/>.
    /// </summary>
    public long MaxResponseBytes { get; init; } = 16 * 1024 * 1024;

    /// <summary>
    /// The credentials a request may name, by name (<c>RDWeb:Http:Credentials:&lt;Name&gt;</c>): none by default.
    /// </summary>
    public Dictionary<string, RDWebHttpCredential> Credentials { get; init; } = [];
}

/// <summary>
/// How a credential is sent.
/// </summary>
public enum RDWebHttpCredentialKind
{
    /// <summary>
    /// <c>Authorization: Bearer &lt;Secret&gt;</c>.
    /// </summary>
    Bearer,

    /// <summary>
    /// <c>Authorization: Basic</c>, the Base64 of the UTF-8 of <c>&lt;User&gt;:&lt;Secret&gt;</c>.
    /// </summary>
    Basic,

    /// <summary>
    /// <c>&lt;HeaderName&gt;: &lt;Secret&gt;</c>.
    /// </summary>
    Header,
}

/// <summary>
/// A secret that the client adds to a request that names it, sent only to the hosts it lists, over <c>https</c>.
/// </summary>
/// <remarks>
/// A program names the credential and need not handle its secret: the client adds it to the request it sends, after the execution policy has allowed the
/// call. The host gives <c>Program.Run</c> its whole configuration, so the site's own code can still read the secret there. Printed
/// (<see cref="ToString"/>), a credential shows its name, its kind and its hosts, never its secret.
/// </remarks>
public sealed class RDWebHttpCredential
{
    /// <summary>
    /// The name a request gives it, the key of <see cref="RDWebHttpOptions.Credentials"/>: the client sets it.
    /// </summary>
    public string Name { get; internal init; } = string.Empty;

    /// <summary>
    /// How it is sent: <see cref="RDWebHttpCredentialKind.Bearer"/> by default.
    /// </summary>
    public RDWebHttpCredentialKind Kind { get; init; }

    /// <summary>
    /// The secret: from an environment file or a secret store, never from a repository.
    /// </summary>
    public string Secret { get; init; } = string.Empty;

    /// <summary>
    /// The hosts it is sent to, by their exact names (<c>api.stripe.com</c>). At least one is required.
    /// </summary>
    public string[] Hosts { get; init; } = [];

    /// <summary>
    /// The user of a <see cref="RDWebHttpCredentialKind.Basic"/> credential.
    /// </summary>
    public string User { get; init; } = string.Empty;

    /// <summary>
    /// The header a <see cref="RDWebHttpCredentialKind.Header"/> credential is sent in.
    /// </summary>
    public string HeaderName { get; init; } = string.Empty;

    // the credential's name, kind and hosts, without its secret: Stripe (Bearer, api.stripe.com).
    public override string ToString() => $"{Name} ({Kind}, {string.Join(", ", Hosts)})";
}
