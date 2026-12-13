using System.Text.RegularExpressions;

namespace NetWatchr.Core.Diagnostics;

/// <summary>
/// Masks what would identify a person or a machine before a line reaches the log: a user's folder, an
/// email address, an address on a private network, and anything shaped like a secret. Localhost and
/// loopback addresses stay, because every game process NetWatchr watches is on them.
/// </summary>
/// <remarks>
/// The same shapes the repository's gitleaks rules keep out of commits (.gitleaks.toml), applied to
/// what the app writes at runtime. Order matters: folders first, so a user name inside a path is masked
/// whole rather than as a fragment.
/// </remarks>
public sealed partial class LogRedactor
{
    public const string UserFolderMask = @"%USERPROFILE%";
    public const string EmailMask = "<email>";
    public const string LanMask = "<lan-address>";
    public const string SecretMask = "<redacted>";

    public string Redact(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;
        text = UserFolder().Replace(text, UserFolderMask);
        text = Email().Replace(text, EmailMask);
        text = LanAddress().Replace(text, LanMask);
        text = Secret().Replace(text, m => m.Groups["key"].Value + m.Groups["sep"].Value + SecretMask);
        return text;
    }

    // C:\Users\<name> or C:/Users/<name>; Windows' shared Public folder is not a person's.
    [GeneratedRegex(@"(?i)\b[a-z]:[\\/]+users[\\/]+(?!public\b)[^\\/\s""'<>|:*?]+")]
    private static partial Regex UserFolder();

    [GeneratedRegex(@"(?i)\b[a-z0-9._%+-]+@[a-z0-9.-]+\.[a-z]{2,}\b")]
    private static partial Regex Email();

    // 10/8, 172.16/12 and 192.168/16: someone's own network.
    [GeneratedRegex(@"\b(?:10\.\d{1,3}|192\.168|172\.(?:1[6-9]|2\d|3[01]))\.\d{1,3}\.\d{1,3}\b")]
    private static partial Regex LanAddress();

    // key=value or key: value for the names secrets travel under.
    [GeneratedRegex(@"(?i)\b(?<key>password|passwd|secret|token|api[_-]?key|access[_-]?key|authorization)(?<sep>\s*[=:]\s*)(?:bearer\s+)?[^\s,;&""']+")]
    private static partial Regex Secret();
}
