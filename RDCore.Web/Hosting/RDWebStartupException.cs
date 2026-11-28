namespace RDCore.Web.Hosting;

/// <summary>
/// The program cannot be served as it is configured: <c>Program.Run</c> did not complete, or a factory, a filter or a service it names cannot be made with
/// the services there are. The host serves nothing.
/// </summary>
public sealed class RDWebStartupException : Exception
{
    /// <summary>
    /// The program cannot be served as it is configured.
    /// </summary>
    /// <param name="message">What is wrong, naming the module, procedure or parameter, in the language of the user interface.</param>
    public RDWebStartupException(string message)
        : base(message)
    {
    }
}
