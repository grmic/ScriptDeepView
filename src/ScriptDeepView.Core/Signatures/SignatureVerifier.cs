using System.Formats.Asn1;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace ScriptDeepView.Core.Signatures;

/// <summary>
/// Contrôle la signature Authenticode d'un script PowerShell, sans PowerShell ni Windows : même calcul sur tous les systèmes, et
/// possible pour un script contenu dans une archive.
/// <para>
/// Deux questions distinctes : le contenu est-il celui qui a été signé (réponse exacte partout), et l'éditeur est-il reconnu
/// (selon les autorités installées sur cet ordinateur ; Mac et Linux ne connaissent pas toutes celles de Windows).
/// </para>
/// <para>Aucun accès au réseau : la révocation du certificat n'est donc pas contrôlée.</para>
/// </summary>
public sealed class SignatureVerifier
{
    private const string SpcIndirectData = "1.3.6.1.4.1.311.2.1.4";
    private const string Rfc3161Timestamp = "1.3.6.1.4.1.311.3.3.1";
    private const string TimestampInfo = "1.2.840.113549.1.9.16.1.4";
    private const string CodeSigning = "1.3.6.1.5.5.7.3.3";
    private const string TimeStamping = "1.3.6.1.5.5.7.3.8";
    private const int MaxNameLength = 200;

    /// <summary>Codages Windows régionaux possibles pour un script sans marque d'encodage.</summary>
    private static readonly int[] AnsiCodePages = [1252, 1250, 1251, 1253, 1254, 1255, 1256, 1257, 1258, 874, 932, 936, 949, 950];

    private readonly X509Certificate2Collection? _roots;

    /// <summary>Contrôle avec les autorités reconnues par l'ordinateur.</summary>
    public SignatureVerifier()
    {
    }

    /// <summary>Contrôle avec ces seules autorités (tests).</summary>
    internal SignatureVerifier(X509Certificate2Collection roots) => _roots = roots;

    /// <param name="data">Contenu brut du fichier : le calcul dépend de son encodage.</param>
    /// <param name="text">Le même contenu, décodé, sans marque d'encodage.</param>
    public ScriptSignature Verify(byte[] data, string text)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (SignatureBlock.Find(text) is not { } block)
        {
            return ScriptSignature.None;
        }

        if (block.Base64 is null)
        {
            return new ScriptSignature(SignatureStatus.Invalid);
        }

        try
        {
            return Verify(data, block);
        }
        catch (Exception ex) when (ex is CryptographicException or AsnContentException or FormatException or ArgumentException or InvalidOperationException or NotSupportedException or OverflowException)
        {
            // Bloc écrit à la main ou abîmé.
            return new ScriptSignature(SignatureStatus.Invalid);
        }
    }

    private ScriptSignature Verify(byte[] data, SignatureBlock block)
    {
        var cms = new SignedCms();
        cms.Decode(Convert.FromBase64String(block.Base64!));
        if (cms.ContentInfo.ContentType.Value != SpcIndirectData || cms.SignerInfos.Count != 1 || cms.SignerInfos[0].Certificate is not { } certificate)
        {
            return new ScriptSignature(SignatureStatus.Invalid);
        }

        var signer = cms.SignerInfos[0];
        var result = new ScriptSignature(
            SignatureStatus.Invalid,
            Name(certificate, forIssuer: false),
            Name(certificate, forIssuer: true),
            certificate.Thumbprint);
        var (algorithm, expected) = ReadDigest(cms.ContentInfo.Content);
        try
        {
            signer.CheckSignature(verifySignatureOnly: true);
        }
        catch (CryptographicException)
        {
            return result;
        }

        if (block.HasTrailingContent)
        {
            return result with { Status = SignatureStatus.Altered };
        }

        var contents = SignedContents(data).ToList();
        var intact = contents.Any(c => Matches(c, algorithm, expected));
        if (!intact)
        {
            return result with
            {
                Status = contents.Any(c => Matches(c.ReplaceLineEndings("\r\n"), algorithm, expected) || Matches(c.ReplaceLineEndings("\n"), algorithm, expected))
                    ? SignatureStatus.LineEndingsChanged
                    : SignatureStatus.Altered,
            };
        }

        var signedAt = ReadTimestamp(signer, cms.Certificates);
        return result with { Status = CheckTrust(certificate, cms.Certificates, CodeSigning, signedAt), TimestampUtc = signedAt };
    }

    /// <summary>
    /// Contenus signés possibles : un seul si le fichier indique son encodage (la marque fait alors partie du contenu signé) ou n'a que
    /// de l'ASCII.
    /// </summary>
    private static IEnumerable<string> SignedContents(byte[] data)
    {
        if (data.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            yield return Cut(Encoding.UTF8.GetString(data));
            yield break;
        }

        if (data.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
        {
            yield return Cut(Encoding.Unicode.GetString(data));
            yield break;
        }

        if (data.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
        {
            yield return Cut(Encoding.BigEndianUnicode.GetString(data));
            yield break;
        }

        yield return Cut(Encoding.UTF8.GetString(data));
        if (Ascii.IsValid(data))
        {
            yield break;
        }

        // Windows lit ces scripts avec le codage régional de l'ordinateur qui les a signés.
        foreach (var page in AnsiCodePages)
        {
            yield return Cut(CodePagesEncodingProvider.Instance.GetEncoding(page)!.GetString(data));
        }

        static string Cut(string text) => SignatureBlock.Find(text) is { } b ? text[..b.ContentLength] : text;
    }

    private static bool Matches(string content, HashAlgorithmName algorithm, byte[] expected)
    {
        return CryptographicOperations.HashData(algorithm, Encoding.Unicode.GetBytes(content)).AsSpan().SequenceEqual(expected);
    }

    /// <summary>SpcIndirectDataContent ::= SEQUENCE { data, messageDigest SEQUENCE { algorithme, empreinte } }.</summary>
    private static (HashAlgorithmName Algorithm, byte[] Digest) ReadDigest(byte[] content)
    {
        var info = new AsnReader(content, AsnEncodingRules.BER).ReadSequence();
        info.ReadEncodedValue();
        var digest = info.ReadSequence();
        var algorithm = HashName(digest.ReadSequence().ReadObjectIdentifier()) ?? throw new CryptographicException();
        return (algorithm, digest.ReadOctetString());
    }

    /// <summary>Date prouvée par un service d'horodatage reconnu ; <c>null</c> sinon.</summary>
    private DateTime? ReadTimestamp(SignerInfo signer, X509Certificate2Collection extra)
    {
        try
        {
            foreach (var attribute in signer.UnsignedAttributes)
            {
                if (attribute.Oid.Value == Rfc3161Timestamp && attribute.Values.Count > 0)
                {
                    return ReadToken(attribute.Values[0].RawData, signer, extra);
                }
            }

            // Ancien format : contre-signature.
            foreach (var counter in signer.CounterSignerInfos)
            {
                var time = counter.SignedAttributes.OfType<CryptographicAttributeObject>()
                    .SelectMany(a => a.Values.OfType<Pkcs9SigningTime>())
                    .Select(t => (DateTime?)t.SigningTime.ToUniversalTime())
                    .FirstOrDefault();
                if (time is { } at && counter.Certificate is { } authority)
                {
                    counter.CheckSignature(verifySignatureOnly: true);
                    return CheckTrust(authority, extra, TimeStamping, at) == SignatureStatus.Valid ? at : null;
                }
            }
        }
        catch (Exception ex) when (ex is CryptographicException or AsnContentException or ArgumentException or InvalidOperationException)
        {
            // Horodatage abîmé : la signature est jugée sans lui.
        }

        return null;
    }

    /// <summary>
    /// Jeton RFC 3161. <see cref="Rfc3161TimestampToken"/> n'est pas utilisé : il refuse les anciens jetons de Microsoft, que Windows accepte
    /// (sans attribut « signing certificate »).
    /// </summary>
    private DateTime? ReadToken(byte[] encoded, SignerInfo signed, X509Certificate2Collection extra)
    {
        var token = new SignedCms();
        token.Decode(encoded);
        if (token.ContentInfo.ContentType.Value != TimestampInfo
            || token.SignerInfos.Count != 1
            || token.SignerInfos[0].Certificate is not { } authority
            || !Rfc3161TimestampTokenInfo.TryDecode(token.ContentInfo.Content, out var info, out _))
        {
            return null;
        }

        token.SignerInfos[0].CheckSignature(verifySignatureOnly: true);
        if (HashName(info.HashAlgorithmId.Value) is not { } algorithm
            || !CryptographicOperations.HashData(algorithm, signed.GetSignature()).AsSpan().SequenceEqual(info.GetMessageHash().Span))
        {
            // Jeton copié d'une autre signature.
            return null;
        }

        var time = info.Timestamp.UtcDateTime;
        var certificates = new X509Certificate2Collection(token.Certificates);
        certificates.AddRange(extra);
        return CheckTrust(authority, certificates, TimeStamping, time) == SignatureStatus.Valid ? time : null;
    }

    private static HashAlgorithmName? HashName(string? oid) => oid switch
    {
        "1.3.14.3.2.26" => HashAlgorithmName.SHA1,
        "2.16.840.1.101.3.4.2.1" => HashAlgorithmName.SHA256,
        "2.16.840.1.101.3.4.2.2" => HashAlgorithmName.SHA384,
        "2.16.840.1.101.3.4.2.3" => HashAlgorithmName.SHA512,
        _ => null,
    };

    private SignatureStatus CheckTrust(X509Certificate2 certificate, X509Certificate2Collection extra, string usage, DateTime? at)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.DisableCertificateDownloads = true;
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid(usage));
        chain.ChainPolicy.ExtraStore.AddRange(extra);
        chain.ChainPolicy.VerificationTime = (at ?? DateTime.UtcNow).ToLocalTime();
        if (_roots is not null)
        {
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.AddRange(_roots);
        }

        if (chain.Build(certificate) && AllowsUsage(certificate, usage))
        {
            return SignatureStatus.Valid;
        }

        var flags = chain.ChainStatus.Aggregate(X509ChainStatusFlags.NoError, (all, s) => all | s.Status);
        const X509ChainStatusFlags unknownRoot = X509ChainStatusFlags.PartialChain | X509ChainStatusFlags.UntrustedRoot;
        const X509ChainStatusFlags unknownRootOrTime = unknownRoot | X509ChainStatusFlags.NotTimeValid;
        if ((flags & ~unknownRootOrTime) != 0 || !AllowsUsage(certificate, usage))
        {
            return SignatureStatus.Refused;
        }

        if ((flags & unknownRoot) != 0)
        {
            return certificate.SubjectName.RawData.AsSpan().SequenceEqual(certificate.IssuerName.RawData) ? SignatureStatus.SelfSigned : SignatureStatus.Unverified;
        }

        return flags == X509ChainStatusFlags.NotTimeValid ? SignatureStatus.Expired : SignatureStatus.Refused;
    }

    /// <summary>Usage écrit dans le certificat : un certificat sans usage précisé conviendrait à tout, Windows le refuse pour du code.</summary>
    private static bool AllowsUsage(X509Certificate2 certificate, string usage) =>
        certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().Any(e => e.EnhancedKeyUsages.OfType<Oid>().Any(o => o.Value == usage));

    /// <summary>Nom affichable : sans caractère de contrôle ni d'inversion du sens de lecture, qui permettraient de tromper le lecteur.</summary>
    private static string? Name(X509Certificate2 certificate, bool forIssuer)
    {
        var sb = new StringBuilder();
        foreach (var rune in certificate.GetNameInfo(X509NameType.SimpleName, forIssuer).EnumerateRunes())
        {
            if (sb.Length >= MaxNameLength)
            {
                break;
            }

            if (Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.OtherNotAssigned))
            {
                sb.Append(rune);
            }
        }

        var name = sb.ToString().Trim();
        return name.Length == 0 ? null : name;
    }
}
