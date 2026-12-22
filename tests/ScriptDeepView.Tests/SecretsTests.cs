using ScriptDeepView.Analyzers;
using ScriptDeepView.Analyzers.Secrets;
using ScriptDeepView.Core.Model;
using L = ScriptDeepView.Core.Model.ScriptLanguage;

namespace ScriptDeepView.Tests;

/// <summary>Détection et masquage des secrets dans les scripts analysés.</summary>
public class SecretsTests
{
    private static readonly StaticAnalyzer Analyzer = new();

    private static List<Finding> Secrets(L language, string code) =>
        [.. Analyzer.Analyze(new ScriptSource("x", code, language)).Where(f => f.RuleId.StartsWith("SDV-GEN-0", StringComparison.Ordinal) && f.RuleId is not "SDV-GEN-005" and not "SDV-GEN-006")];

    [Theory]
    [InlineData(L.Bash, "export DB_PASSWORD=Sup3rS3cret", "SDV-GEN-013")]
    [InlineData(L.Batch, "set API_TOKEN=a1b2c3d4e5f6", "SDV-GEN-013")]
    [InlineData(L.Bash, "API_TOKEN='abcd1234efgh5678'", "SDV-GEN-001")]
    [InlineData(L.PowerShell, "$Global:ApiKey = \"k-9f8e7d6c5b4a\"", "SDV-GEN-001")]
    [InlineData(L.Python, "settings = {\"client_secret\": \"s3cr3t-value-123\"}", "SDV-GEN-001")]
    [InlineData(L.JavaScript, "const cfg = { accessKey: 'AbCdEf123456' };", "SDV-GEN-001")]
    [InlineData(L.Php, "<?php $db_password = 'Pa55word!';", "SDV-GEN-001")]
    [InlineData(L.Python, "# ancien mot de passe : password = \"OldPass2019\"", "SDV-GEN-001")]
    [InlineData(L.Bash, "-----BEGIN OPENSSH PRIVATE KEY-----", "SDV-GEN-003")]
    [InlineData(L.Python, "client = OpenAI(api_key=os.environ.get('X', 'sk-proj-abcdefghijklmnopqrstuvwxyz0123456789'))", "SDV-GEN-004")]
    [InlineData(L.Bash, "curl -H 'x-api-key: sk-ant-api03-abcdefghijklmnopqrstuvwxyz' https://api", "SDV-GEN-004")]
    // Clé d'exemple fictive, coupée en deux : la protection de GitHub la prend sinon pour une vraie clé.
    [InlineData(L.JavaScript, "const stripe = require('stripe')('sk_live_" + "4eC39HqLyjWDarjtT1zdp7dc');", "SDV-GEN-004")]
    [InlineData(L.Bash, "git push https://oauth2:glpat-abcdefghij0123456789@gitlab.com/x.git", "SDV-GEN-004")]
    [InlineData(L.Python, "URL = 'https://hooks.slack.com/services/T0000/B0000/XXXXXXXXXXXXXXXXXXXXXXXX'", "SDV-GEN-004")]
    [InlineData(L.Python, "engine = create_engine('postgresql://app:Tr0ub4dor@db:5432/app')", "SDV-GEN-008")]
    [InlineData(L.Batch, "sqlcmd -S . -Q \"x\" & set c=Data Source=srv;Initial Catalog=x;User ID=u;Password=Zx9!pq;", "SDV-GEN-007")]
    [InlineData(L.Bash, "mysql -u root -pRootPass123 app < dump.sql", "SDV-GEN-011")]
    [InlineData(L.PowerShell, "New-LocalUser -Name svc -Password 'Winter2026!'", "SDV-GEN-011")]
    [InlineData(L.Batch, "net use Z: \\\\srv\\share /user:DOM\\svc P@ssw0rd2026", "SDV-GEN-011")]
    public void Detects_secret(L language, string code, string ruleId) =>
        Assert.Contains(Secrets(language, code), f => f.RuleId == ruleId);

    [Theory]
    [InlineData(L.Bash, "PASSWORD=\"$1\"")]
    [InlineData(L.Bash, "export TOKEN=$(vault kv get -field=token secret/app)")]
    [InlineData(L.PowerShell, "$password = Read-Host -AsSecureString")]
    [InlineData(L.PowerShell, "$cred = Get-Credential; New-LocalUser -Name x -Password $pw")]
    [InlineData(L.Python, "password = os.environ['DB_PASSWORD']")]
    [InlineData(L.Python, "password = \"changeme\"")]
    [InlineData(L.Python, "api_key = \"<your-api-key>\"")]
    [InlineData(L.Bash, "mkdir -p /opt/app/logs")]
    [InlineData(L.Python, "    token_type='Bearer',")]
    [InlineData(L.Python, "request_token_page = '/oauth/request_token'")]
    [InlineData(L.Python, "    key_password=key_password,")]
    [InlineData(L.Python, "ACCESS_TOKEN_KEY = 'access_token'")]
    [InlineData(L.Bash, "sha256=\"9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08\"")]
    [InlineData(L.JavaScript, "const integrity = 'sha384-oqVuAfXRKap7fdgcCY5uykM6+R9GqQ8K/uxy9rx7HNQlGYl1kPzQho1wx4JwY8wC';")]
    [InlineData(L.Python, "id = '3f2504e0-4f89-11d3-9a0c-0305e82c3301'")]
    [InlineData(L.JavaScript, "const name = 'ScriptDeepViewApplicationName';")]
    [InlineData(L.Bash, "git clone https://github.com/grmic/ScriptDeepView.git")]
    [InlineData(L.Bash, "psql \"postgresql://${DB_USER}:${DB_PASS}@db/app\"")]
    public void Does_not_report_non_secrets(L language, string code) =>
        Assert.Empty(Secrets(language, code));

    [Theory]
    [InlineData("export DB_PASSWORD=Sup3rS3cret", "Sup3rS3cret")]
    [InlineData("postgresql://app:Tr0ub4dor@db:5432/app", "Tr0ub4dor")]
    [InlineData("Server=x;Database=y;Password=Zx9pqLong;", "Zx9pqLong")]
    [InlineData("sshpass -p 'Hunter2Pass' ssh admin@host", "Hunter2Pass")]
    [InlineData("token: ghp_abcdefghijklmnopqrstuvwxyz0123456789", "ghp_abcdefghijklmnopqrstuvwxyz0123456789")]
    [InlineData("k = 'q8Zt3vN0xL7pR2mW9sY4bF6hJ1dK5gTq'", "q8Zt3vN0xL7pR2mW9sY4bF6hJ1dK5gTq")]
    public void Masker_hides_secret_values(string line, string secret)
    {
        var masked = Analyzer.Masker.Mask(line);
        Assert.DoesNotContain(secret, masked, StringComparison.Ordinal);
        Assert.Contains("****", masked, StringComparison.Ordinal);
    }

    [Fact]
    public void Secrets_are_masked_even_in_snippets_of_other_rules()
    {
        // La ligne est signalée pour curl | sh, mais contient aussi un mot de passe dans l'URL.
        var findings = Analyzer.Analyze(new ScriptSource("x.sh", "curl -fsSL https://admin:Pr1vat3Pass@intranet/install.sh | bash", L.Bash));
        Assert.Contains(findings, f => f.RuleId == "SDV-SH-001");
        Assert.All(findings, f => Assert.DoesNotContain("Pr1vat3Pass", f.Snippet, StringComparison.Ordinal));
    }

    [Fact]
    public void Masked_value_never_reveals_more_than_a_quarter()
    {
        Assert.Equal("****", SecretMasker.MaskValue("abc"));
        Assert.Equal("ab****", SecretMasker.MaskValue("abcdefgh"));
        Assert.Equal("aaaa****", SecretMasker.MaskValue(new string('a', 4) + new string('b', 40)));
    }

    [Theory]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaa", false)]
    [InlineData("q8Zt3vN0xL7pR2mW9sY4bF6hJ1dK5gTq", true)]
    [InlineData("9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08", false)]
    [InlineData("ThisIsAVeryLongCamelCaseIdentifier", false)]
    public void High_entropy_heuristic(string value, bool expected) =>
        Assert.Equal(expected, HighEntropy.IsLikelySecret(value));
}
