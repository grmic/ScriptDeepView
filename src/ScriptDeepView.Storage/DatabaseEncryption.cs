using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace ScriptDeepView.Storage;

/// <summary>
/// Sauvegarde chiffrée par mot de passe : clé dérivée par PBKDF2-HMAC-SHA256, contenu en AES-256-GCM par blocs de 1 Mio.
/// </summary>
/// <remarks>
/// En-tête (39 octets, authentifié avec chaque bloc) : signature (8), itérations (4), taille de bloc (4), sel (16), préfixe de nonce (7).
/// Nonce d'un bloc : préfixe (7), numéro (4), marque du dernier bloc (1). Des blocs déplacés, retirés ou tronqués sont donc refusés.
/// </remarks>
public static class DatabaseEncryption
{
    /// <summary>Itérations PBKDF2-HMAC-SHA256 recommandées par l'OWASP.</summary>
    internal const int Iterations = 600_000;

    private const int MinIterations = 100_000;

    /// <summary>Borne les itérations lues dans un fichier : un fichier piégé ne peut pas bloquer l'application.</summary>
    private const int MaxIterations = 5_000_000;

    private const int ChunkSize = 1 << 20;
    private const int TagSize = 16;
    private const int SaltOffset = 16;
    private const int SaltSize = 16;
    private const int PrefixOffset = SaltOffset + SaltSize;
    private const int PrefixSize = 7;
    private const int HeaderSize = PrefixOffset + PrefixSize;

    private static ReadOnlySpan<byte> Magic => "SDVBAK01"u8;

    /// <summary>Vrai si le fichier porte la signature d'une sauvegarde chiffrée.</summary>
    public static bool IsEncrypted(string path)
    {
        using var stream = OpenRead(path);
        Span<byte> start = stackalloc byte[8];
        return stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) == start.Length && start.SequenceEqual(Magic);
    }

    public static void Encrypt(string source, string destination, string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        var header = new byte[HeaderSize];
        Magic.CopyTo(header);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(8), Iterations);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(12), ChunkSize);
        RandomNumberGenerator.Fill(header.AsSpan(SaltOffset));

        using var input = OpenRead(source);
        using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);
        using var aes = CreateCipher(password, header, Iterations);
        output.Write(header);

        var plain = new byte[ChunkSize];
        var cipher = new byte[ChunkSize];
        var tag = new byte[TagSize];
        var remaining = input.Length;
        uint index = 0;
        do
        {
            var size = (int)Math.Min(ChunkSize, remaining);
            input.ReadExactly(plain, 0, size);
            remaining -= size;
            aes.Encrypt(Nonce(header, index, remaining == 0), plain.AsSpan(0, size), cipher.AsSpan(0, size), tag, header);
            output.Write(cipher, 0, size);
            output.Write(tag);
            index = checked(index + 1);
        }
        while (remaining > 0);
        CryptographicOperations.ZeroMemory(plain);
        output.Flush(flushToDisk: true);
    }

    /// <exception cref="DatabaseException">Mot de passe incorrect, fichier modifié ou incomplet.</exception>
    public static void Decrypt(string source, string destination, string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        using var input = OpenRead(source);
        var header = new byte[HeaderSize];
        if (input.ReadAtLeast(header, HeaderSize, throwOnEndOfStream: false) < HeaderSize || !header.AsSpan(0, 8).SequenceEqual(Magic))
        {
            throw new DatabaseException(DatabaseProblem.EncryptedFileDamaged);
        }

        var iterations = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(8));
        var remaining = input.Length - HeaderSize;
        if (iterations is < MinIterations or > MaxIterations
            || BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(12)) != ChunkSize
            || remaining < TagSize)
        {
            throw new DatabaseException(DatabaseProblem.EncryptedFileDamaged);
        }

        using var aes = CreateCipher(password, header, iterations);
        using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);
        var cipher = new byte[ChunkSize + TagSize];
        var plain = new byte[ChunkSize];
        for (uint index = 0; remaining > 0; index = checked(index + 1))
        {
            var size = (int)Math.Min(cipher.Length, remaining);
            if (size < TagSize)
            {
                throw new DatabaseException(DatabaseProblem.EncryptedFileDamaged);
            }

            input.ReadExactly(cipher, 0, size);
            remaining -= size;
            var length = size - TagSize;
            try
            {
                aes.Decrypt(Nonce(header, index, remaining == 0), cipher.AsSpan(0, length), cipher.AsSpan(length, TagSize), plain.AsSpan(0, length), header);
            }
            catch (AuthenticationTagMismatchException ex)
            {
                throw new DatabaseException(index == 0 ? DatabaseProblem.WrongPassword : DatabaseProblem.EncryptedFileDamaged, inner: ex);
            }

            output.Write(plain, 0, length);
        }

        CryptographicOperations.ZeroMemory(plain);
    }

    private static AesGcm CreateCipher(string password, byte[] header, int iterations)
    {
        // Forme normalisée : le même mot de passe accentué donne les mêmes octets sous macOS et sous Windows.
        var secret = Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormKC));
        var key = Rfc2898DeriveBytes.Pbkdf2(secret, header.AsSpan(SaltOffset, SaltSize), iterations, HashAlgorithmName.SHA256, 32);
        try
        {
            return new AesGcm(key, TagSize);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static byte[] Nonce(byte[] header, uint index, bool last)
    {
        var nonce = new byte[12];
        header.AsSpan(PrefixOffset, PrefixSize).CopyTo(nonce);
        BinaryPrimitives.WriteUInt32BigEndian(nonce.AsSpan(PrefixSize), index);
        nonce[^1] = last ? (byte)1 : (byte)0;
        return nonce;
    }

    private static FileStream OpenRead(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
}
