using System.Security.Cryptography;
using System.Text;

namespace SevenZipGitBackup.Security;

/// <summary>Holds a password in memory and zeroes it on dispose.</summary>
public sealed class SecretBuffer : IDisposable
{
    private char[]? _characters;
    private bool _disposed;

    private SecretBuffer(char[] characters) => _characters = characters;

    public static SecretBuffer FromString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new SecretBuffer(value.ToCharArray());
    }

    public int Length => _characters?.Length ?? 0;

    public ReadOnlySpan<char> Characters => _characters ?? [];

    public async Task WriteUtf8LineAsync(Stream stream, CancellationToken cancellationToken)
    {
        var chars = _characters ?? throw new ObjectDisposedException(nameof(SecretBuffer));
        var bytes = Encoding.UTF8.GetBytes(chars);
        try
        {
            await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            await stream.WriteAsync("\r\n"u8.ToArray(), cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public byte[] ToUtf8Bytes()
    {
        var chars = _characters ?? throw new ObjectDisposedException(nameof(SecretBuffer));
        return Encoding.UTF8.GetBytes(chars);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (_characters is not null)
        {
            Array.Clear(_characters);
            _characters = null;
        }

        _disposed = true;
    }
}
