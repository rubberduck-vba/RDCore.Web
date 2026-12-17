using RDCore.SDK.Extensibility.Libraries;
using RDCore.SDK.Runtime.Abstract.Execution;

namespace RDCore.Web.Runtime;

/// <summary>
/// Makes the provider of the RDWeb library's calls in a runtime session: <c>RDWeb.Results</c>, the request's context, and the builder that
/// <c>Program.Run</c> is given.
/// </summary>
public sealed class RDWebLibraryFactory : IExtensionLibraryFactory
{
    /// <inheritdoc/>
    public IExternalCallProvider Create(IRuntimeSession session, IExtensionRuntime runtime) => new RDWebCallProvider(runtime);
}
