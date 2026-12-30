using System.Diagnostics;
using Island.Core.Clipboard;

namespace Island.Core.Tests.Clipboard;

public class SensitiveContentDetectorTests
{
    // Assembled at run time so secret scanners do not flag this file. None of these are real.
    private static string Fill(string prefix, int length) => prefix + string.Concat(Enumerable.Range(0, length).Select(i => "aB3dE5gH7jK9"[i % 12]));

    public static TheoryData<string> Secrets => new()
    {
        "-----BEGIN " + "RSA PRIVATE KEY-----\nMIIE", "-----BEGIN " + "PRIVATE KEY-----", "-----BEGIN PGP " + "PRIVATE KEY BLOCK-----",
        Fill("ghp" + "_", 36), Fill("github_pat" + "_", 60), Fill("sk-" + "proj-", 40), Fill("sk-" + "ant-api03-", 60), Fill("glpat" + "-", 20),
        "AKIA" + "IOSFODNN7EXAMPLE", Fill("xoxb" + "-", 30), Fill("sk_" + "live_", 24), Fill("npm" + "_", 36), "AIza" + Fill("", 35),
        "my token is " + Fill("ghp" + "_", 36) + " ok",
        "eyJhbGciOiJIUzI1NiJ9" + ".eyJzdWIiOiIxMjM0NTY3ODkwIn0" + ".dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U",
        "postgres://admin:hunter22@db.example.com/app", "Authorization: Bearer " + Fill("", 30), "DB_PASSWORD=hunter22\nX=1", "export API_KEY='abcdef123'",
        "4111 1111 1111 1111", "4111111111111111", "card 5555-5555-5555-4444 exp", "3782 822463 10005",
        "xK9#mP2$vL5q", "Tr0ub4dor&3xyz", "aZ3kLm9QwX7pRt2VbN8s",
    };

    [Theory, MemberData(nameof(Secrets))]
    public void Detects(string text) => Assert.NotNull(SensitiveContentDetector.Detect(text));

    [Theory]
    [InlineData("Hello, world! Meet at 10:30 on 2026-01-02.")]
    [InlineData("e267ef7f3c1c0a9d8b7e6f5a4b3c2d1e0f9a8b7c")] // commit id
    [InlineData("550e8400-e29b-41d4-a716-446655440000")]
    [InlineData("getUserByIdAndName2")]
    [InlineData("MyApplication-v2.10.3-Beta1.zip")]
    [InlineData(@"C:\Users\Someone\Documents\Report2026Final.docx")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("John.Smith1985@Example.com")]
    [InlineData("1735550000000")] // Unix milliseconds
    [InlineData("4111 1111 1111 1112")] // fails the checksum
    [InlineData("+49 170 1234567")]
    [InlineData("MAX_TOKENS=1000000")]
    [InlineData("password = GetPassword(user)")]
    [InlineData("TOKEN=${GITHUB_TOKEN}")]
    [InlineData("ask-me-anything-about-kubernetes")]
    [InlineData("Donaudampfschifffahrtsgesellschaft")]
    [InlineData("")]
    public void Ignores(string text) => Assert.Null(SensitiveContentDetector.Detect(text));

    [Theory]
    [InlineData('1')]
    [InlineData('-')]
    [InlineData('A')]
    [InlineData(':')]
    [InlineData('/')]
    public void Large_repetitive_input_is_fast(char c)
    {
        var watch = Stopwatch.StartNew();
        SensitiveContentDetector.Detect(new string(c, ClipContent.MaxTextLength));
        SensitiveContentDetector.Detect(string.Concat(Enumerable.Repeat("eyJ" + c + "sk-://a:", 100_000)));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
    }
}
