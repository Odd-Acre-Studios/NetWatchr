using NetWatchr.Core.Diagnostics;

namespace NetWatchr.Core.Tests;

/// <summary>
/// What never reaches the log. These fixtures are the only place the repository holds a user folder or a
/// LAN address on purpose; .gitleaks.toml allows exactly these two rules in this file.
/// </summary>
public sealed class LogRedactorTests
{
    private readonly LogRedactor _redactor = new();

    [Theory]
    [InlineData(@"opened C:\Users\jsmith\AppData\Roaming\x", @"opened %USERPROFILE%\AppData\Roaming\x")]
    [InlineData("opened c:/users/J.Smith/Desktop/a.log", "opened %USERPROFILE%/Desktop/a.log")]
    public void AUsersFolderIsMasked(string line, string expected) => _redactor.Redact(line).Should().Be(expected);

    [Fact]
    public void WindowsSharedPublicFolderStays() =>
        _redactor.Redact(@"C:\Users\Public\Documents").Should().Be(@"C:\Users\Public\Documents");

    [Fact]
    public void AnEmailIsMasked() =>
        _redactor.Redact("signed in as someone@example.invalid today").Should().Be("signed in as <email> today");

    [Theory]
    [InlineData("10.0.0.7")]
    [InlineData("172.20.1.2")]
    [InlineData("192.168.1.20")]
    public void APrivateNetworkAddressIsMasked(string address) =>
        _redactor.Redact("client at " + address + ":7979").Should().Be("client at <lan-address>:7979");

    [Theory]
    [InlineData("127.0.0.1:7979")]
    [InlineData("localhost:7979")]
    [InlineData("192.0.2.4:7979")]
    [InlineData("172.32.0.1:7979")]
    public void LoopbackAndPublicLookingAddressesStay(string address) =>
        _redactor.Redact("server at " + address).Should().Be("server at " + address);

    [Theory]
    [InlineData("token=abc123def", "token=<redacted>")]
    [InlineData("Authorization: Bearer abc.def.ghi", "Authorization: <redacted>")]
    [InlineData("api_key = s3cr3t, next", "api_key = <redacted>, next")]
    public void ASecretValueIsMaskedButItsNameStays(string line, string expected) =>
        _redactor.Redact(line).Should().Be(expected);

    [Fact]
    public void TheTypedLogRedactsWhatItWrites()
    {
        var lines = new List<string>();
        var log = new DiagLog(new ListSink(lines), new LogRedactor());
        log.UpdateFailed(@"could not write C:\Users\jsmith\x");
        lines.Should().Equal(@"[Warn] Updates: check failed: could not write %USERPROFILE%\x");
    }

    [Fact]
    public void ACrashIsLoggedWithItsTypeMessageAndStackRedacted()
    {
        var lines = new List<string>();
        var log = new DiagLog(new ListSink(lines), new LogRedactor());
        Exception error;
        try
        {
            throw new InvalidOperationException(@"bad index in C:\Users\jsmith\x");
        }
        catch (InvalidOperationException caught)
        {
            error = caught;
        }
        log.Crashed("UI thread", error);
        lines.Single().Should().StartWith(@"[Error] Crash: UI thread: System.InvalidOperationException: bad index in %USERPROFILE%\x")
            .And.Contain(nameof(ACrashIsLoggedWithItsTypeMessageAndStackRedacted), "the stack shows where");
    }

    private sealed class ListSink(List<string> lines) : IDiagSink
    {
        public void Write(DiagLevel level, string scope, string message) => lines.Add($"[{level}] {scope}: {message}");
    }
}
