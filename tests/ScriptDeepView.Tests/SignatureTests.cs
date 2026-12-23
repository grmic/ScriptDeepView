using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Core.Discovery;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Core.Signatures;
using ScriptDeepView.Storage;

namespace ScriptDeepView.Tests;

/// <summary>Signature des scripts PowerShell, avec des certificats créés pour le test. Rien n'est exécuté.</summary>
public sealed class SignatureTests : IDisposable
{
    private const string CodeSigning = "1.3.6.1.5.5.7.3.3";
    private const string Script = "Write-Host 'été'\r\nGet-Date\r\n";

    private readonly RSA _rootKey = RSA.Create(2048);
    private readonly X509Certificate2 _root;

    public SignatureTests()
    {
        var request = new CertificateRequest("CN=Test Root", _rootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        _root = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddYears(-5), DateTimeOffset.UtcNow.AddYears(5));
    }

    public void Dispose()
    {
        _root.Dispose();
        _rootKey.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private X509Certificate2 NewSigner(string name = "CN=Éditeur", string usage = CodeSigning, bool expired = false)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(name, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(usage)], false));
        using var certificate = request.Create(_root, DateTimeOffset.UtcNow.AddYears(-2), DateTimeOffset.UtcNow.AddYears(expired ? -1 : 1), RandomNumberGenerator.GetBytes(8));
        return certificate.CopyWithPrivateKey(key);
    }

    internal static byte[] Sign(string script, X509Certificate2 signer, Encoding? encoding = null)
    {
        encoding ??= new UTF8Encoding(false);
        var bom = encoding.GetPreamble();
        var signed = (bom.Length > 0 ? "\uFEFF" : string.Empty) + script;
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            using (writer.PushSequence())
            {
                writer.WriteObjectIdentifier("1.3.6.1.4.1.311.2.1.30");
            }

            using (writer.PushSequence())
            {
                using (writer.PushSequence())
                {
                    writer.WriteObjectIdentifier("2.16.840.1.101.3.4.2.1");
                    writer.WriteNull();
                }

                writer.WriteOctetString(SHA256.HashData(Encoding.Unicode.GetBytes(signed)));
            }
        }

        var cms = new SignedCms(new ContentInfo(new Oid("1.3.6.1.4.1.311.2.1.4"), writer.Encode()));
        cms.ComputeSignature(new CmsSigner(signer) { IncludeOption = X509IncludeOption.EndCertOnly });
        var lines = Convert.ToBase64String(cms.Encode()).Chunk(64).Select(c => "# " + new string(c));
        return [.. bom, .. encoding.GetBytes($"{script}\r\n# SIG # Begin signature block\r\n{string.Join("\r\n", lines)}\r\n# SIG # End signature block\r\n")];
    }

    /// <summary>Script auto-signé, puis modifié (captures des écrans).</summary>
    internal static void WriteAltered(string path)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Service informatique", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var signer = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        File.WriteAllBytes(path, Replace(Sign("Copy-Item .\\app D:\\app -Recurse\r\n", signer), ".\\app", ".\\app2"));
    }

    private ScriptSignature Verify(byte[] data, bool trusted = true) =>
        new SignatureVerifier(trusted ? [_root] : []).Verify(data, TextDecoder.TryDecode(data)!);

    private static byte[] Replace(byte[] data, string old, string value) => Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(data).Replace(old, value, StringComparison.Ordinal));

    [Fact]
    public void Intact_script_from_a_known_publisher_is_valid_in_every_encoding()
    {
        using var signer = NewSigner();
        Encoding[] encodings = [new UTF8Encoding(false), new UTF8Encoding(true), Encoding.Unicode, CodePagesEncodingProvider.Instance.GetEncoding(1252)!, CodePagesEncodingProvider.Instance.GetEncoding(1250)!];
        Assert.All(encodings, e =>
        {
            var signature = Verify(Sign(Script, signer, e));
            Assert.Equal(SignatureStatus.Valid, signature.Status);
            Assert.Equal("Éditeur", signature.Signer);
            Assert.Equal("Test Root", signature.Issuer);
            Assert.Equal(signer.Thumbprint, signature.Thumbprint);
        });
    }

    [Fact]
    public void Unknown_authority_is_never_reported_as_valid()
    {
        using var signer = NewSigner("CN=Microsoft Corporation");
        var data = Sign(Script, signer);
        Assert.Equal(SignatureStatus.Unverified, Verify(data, trusted: false).Status);
        // Autorités de l'ordinateur qui exécute le test.
        Assert.Equal(SignatureStatus.Unverified, new SignatureVerifier().Verify(data, TextDecoder.TryDecode(data)!).Status);

        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Microsoft Corporation", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(CodeSigning)], false));
        using var self = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        Assert.Equal(SignatureStatus.SelfSigned, Verify(Sign(Script, self)).Status);
    }

    [Fact]
    public void Expired_or_unsuitable_certificate_is_not_valid()
    {
        using var expired = NewSigner(expired: true);
        using var server = NewSigner(usage: "1.3.6.1.5.5.7.3.1");
        Assert.Equal(SignatureStatus.Expired, Verify(Sign(Script, expired)).Status);
        Assert.Equal(SignatureStatus.Refused, Verify(Sign(Script, server)).Status);
    }

    [Fact]
    public void Any_change_breaks_the_signature_except_line_endings_reported_apart()
    {
        using var signer = NewSigner();
        var data = Sign(Script, signer);
        Assert.Equal(SignatureStatus.Altered, Verify(Replace(data, "Get-Date", "Get-Dat3")).Status);
        Assert.Equal(SignatureStatus.Altered, Verify([.. data, .. "Remove-Item x\r\n"u8]).Status);
        Assert.Equal(SignatureStatus.Altered, Verify([.. "iex $x\r\n"u8, .. data]).Status);
        Assert.Equal(SignatureStatus.LineEndingsChanged, Verify(Replace(data, "\r\n", "\n")).Status);
        Assert.Equal(SignatureStatus.Valid, Verify([.. data, .. "\r\n"u8]).Status);
    }

    [Fact]
    public void Forged_or_damaged_blocks_are_invalid_and_never_throw()
    {
        using var signer = NewSigner();
        var data = Sign(Script, signer);
        var text = Encoding.UTF8.GetString(data);
        Assert.Equal(SignatureStatus.Invalid, Verify(Replace(data, "# SIG # End signature block", string.Empty)).Status);
        Assert.Equal(SignatureStatus.Invalid, Verify("Get-Date\r\n# SIG # Begin signature block\r\n# AAAA\r\n# SIG # End signature block\r\n"u8.ToArray()).Status);
        Assert.Equal(SignatureStatus.Invalid, Verify("Get-Date\r\n# SIG # Begin signature block\r\n# SIG # End signature block\r\n"u8.ToArray()).Status);

        // Octets modifiés un peu partout : jamais « valide » avec un autre contenu, jamais d'exception.
        var block = SignatureBlock.Find(text)!;
        var cms = Convert.FromBase64String(block.Base64!);
        for (var i = 0; i < cms.Length; i += 7)
        {
            var bad = (byte[])cms.Clone();
            bad[i] ^= 0x41;
            var forged = Encoding.UTF8.GetBytes($"iex $x\r\n# SIG # Begin signature block\r\n# {Convert.ToBase64String(bad)}\r\n# SIG # End signature block\r\n");
            Assert.True(Verify(forged).IsBroken);
        }
    }

    [Fact]
    public void Mention_of_the_marker_is_not_a_signature_and_hidden_code_stays_visible()
    {
        Assert.Null(SignatureBlock.Find("$m = '# SIG # Begin signature block'\n"));
        Assert.Null(SignatureBlock.Find("  # SIG # Begin signature block\n"));

        const string hidden = "Get-Date\n# SIG # Begin signature block\n# QUJD\niex $evil\n# SIG # End signature block\n";
        Assert.Equal(hidden, SignatureBlock.Strip(hidden));
        const string after = "Get-Date\n# SIG # Begin signature block\n# QUJD\n# SIG # End signature block\niex $evil\n";
        Assert.Equal(after, SignatureBlock.Strip(after));
        Assert.Equal("Get-Date\n# SIG # Begin signature block\n", SignatureBlock.Strip("Get-Date\n# SIG # Begin signature block\n# QUJD\n# SIG # End signature block\n"));
    }

    [Fact]
    public void Publisher_name_cannot_carry_control_or_reordering_characters()
    {
        using var signer = NewSigner("CN=\"Micro\u202Esoft\u001B[31m\"");
        Assert.Equal("Microsoft[31m", Verify(Sign(Script, signer)).Signer);
    }

    [Fact]
    public async Task Scan_stores_reports_and_flags_only_broken_signatures()
    {
        using var dir = new TempDir();
        using var signer = NewSigner("CN=<b>Éditeur</b>");
        var data = Sign(Script, signer);
        Directory.CreateDirectory(dir.Combine("s"));
        await System.IO.File.WriteAllBytesAsync(dir.Combine("s/intact.ps1"), data, Ct);
        await System.IO.File.WriteAllBytesAsync(dir.Combine("s/modifie.ps1"), Replace(data, "Get-Date", "Get-Process"), Ct);
        dir.Write("s/simple.ps1", "Get-Date\n");
        dir.Write("s/autre.sh", "#!/bin/bash\necho a\n");
        await using var store = await ScanStore.OpenAsync(dir.Combine("scans.db"), Ct);
        var analyzer = new StaticAnalyzer();
        var service = new ScanService(analyzer);
        var request = new ScanRequest(new DiscoveryOptions { Roots = [dir.Combine("s")] });
        await service.RunAsync(request, store, ct: Ct);
        // Second scan : constats repris, signature contrôlée à nouveau.
        var summary = await service.RunAsync(request, store, ct: Ct);
        Assert.Equal(4, summary.Reused);

        var report = (await ScanReportBuilder.BuildAsync(store, summary.ScanId, analyzer.Describe, ct: Ct))!;
        FileReport File(string name) => report.Files.Single(f => f.Path.EndsWith(name, StringComparison.Ordinal));
        Assert.Equal("Unverified", File("intact.ps1").Signature!.Status);
        Assert.Equal("Altered", File("modifie.ps1").Signature!.Status);
        Assert.Equal("NotSigned", File("simple.ps1").Signature!.Status);
        Assert.Null(File("autre.sh").Signature);
        Assert.Equal(["modifie.ps1"], report.Files.Where(f => f.Findings.Any(x => x.RuleId == ScriptSignature.RuleId)).Select(f => Path.GetFileName(f.Path)));

        var html = HtmlReportWriter.Render(report);
        Assert.Contains("&lt;b&gt;&#201;diteur&lt;/b&gt;", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>Éditeur", html, StringComparison.Ordinal);
        Assert.Contains("\"signature\"", ScanReportBuilder.ToJson(report), StringComparison.Ordinal);
    }

    [Fact]
    public void Signature_block_is_not_sent_to_the_model()
    {
        using var signer = NewSigner();
        var data = Sign(Script, signer);
        var (parts, truncated) = ScriptPromptBuilder.BuildParts(new ScriptPromptInput(new ScriptSource("a.ps1", TextDecoder.TryDecode(data)!, ScriptLanguage.PowerShell), null, []));
        Assert.False(truncated);
        Assert.DoesNotContain("MII", Assert.Single(parts).User, StringComparison.Ordinal);
        Assert.Contains("Get-Date", parts[0].User, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_status_has_texts()
    {
        var keys = Core.Localization.Strings.NeutralKeys().ToHashSet();
        Assert.All(Enum.GetNames<SignatureStatus>(), s =>
        {
            Assert.Contains("Enum.SignatureStatus." + s, keys);
            Assert.Contains("Signature." + s, keys);
        });
    }
}
