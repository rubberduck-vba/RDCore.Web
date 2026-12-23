using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;
using System.Collections;
using System.Text;

namespace RDCore.Web.Tests.Host;

/// <summary>
/// A folder of files that live in memory: the text each path holds, by its exact case, and the paths that were asked to be watched. A folder exists
/// when a file's path starts with it. No file system is touched.
/// </summary>
internal sealed class InMemoryFileProvider(IReadOnlyDictionary<string, string>? files = null) : IFileProvider
{
    private readonly IReadOnlyDictionary<string, string> _files = files ?? new Dictionary<string, string>();

    private readonly List<string> _watched = [];

    /// <summary>
    /// The paths a change token was asked for.
    /// </summary>
    public IReadOnlyList<string> Watched => _watched;

    public IFileInfo GetFileInfo(string subpath)
        => _files.TryGetValue(subpath.TrimStart('/'), out var text) ? new InMemoryFileInfo(subpath, text) : new NotFoundFileInfo(subpath);

    public IDirectoryContents GetDirectoryContents(string subpath)
    {
        var folder = subpath.Trim('/');
        return _files.Keys.Any(path => folder.Length == 0 || path.StartsWith($"{folder}/", StringComparison.Ordinal))
            ? new InMemoryFolder()
            : NotFoundDirectoryContents.Singleton;
    }

    public IChangeToken Watch(string filter)
    {
        _watched.Add(filter);
        return NullChangeToken.Singleton;
    }

    // a folder that exists: what it holds is not listed.
    private sealed class InMemoryFolder : IDirectoryContents
    {
        public bool Exists => true;
        public IEnumerator<IFileInfo> GetEnumerator() => throw new NotSupportedException();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class InMemoryFileInfo(string name, string text) : IFileInfo
    {
        private readonly byte[] _bytes = Encoding.UTF8.GetBytes(text);

        public bool Exists => true;
        public long Length => _bytes.Length;
        public string? PhysicalPath => null;
        public string Name => name;
        public DateTimeOffset LastModified => DateTimeOffset.UnixEpoch;
        public bool IsDirectory => false;
        public Stream CreateReadStream() => new MemoryStream(_bytes, writable: false);
    }
}
