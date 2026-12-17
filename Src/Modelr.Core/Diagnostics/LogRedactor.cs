using System.Text.RegularExpressions;

namespace Modelr.Core.Diagnostics;

/// <summary>
/// Masks secrets and personal details before a line is logged, stored or sent: programs print full paths, and a path
/// names its user.
/// </summary>
public sealed partial class LogRedactor
{
    public const string Mask = "<redacted>";

    private volatile string[] _hidden = [];

    /// <summary>Also masks these exact values, such as the Mac's address, wherever they appear as whole words.</summary>
    public void Hide(IEnumerable<string> values) =>
        _hidden = [.. values.Where(v => v.Length > 1).OrderByDescending(v => v.Length).Select(v => $@"(?<!\w){Regex.Escape(v)}(?!\w)")];

    public string Redact(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;
        foreach (string hidden in _hidden)
            text = Regex.Replace(text, hidden, Mask, RegexOptions.IgnoreCase);
        text = WindowsFolder().Replace(text, "%USERPROFILE%");
        text = HomeFolder().Replace(text, "~");
        text = Email().Replace(text, "<email>");
        text = LanAddress().Replace(text, "<lan-address>");
        // Before key=value, which would keep the token in "Authorization: Bearer <token>".
        text = Bearer().Replace(text, "Bearer " + Mask);
        text = HuggingFaceToken().Replace(text, Mask);
        return KeyValue().Replace(text, m => m.Groups["key"].Value + m.Groups["sep"].Value + Mask);
    }

    [GeneratedRegex(@"(?i)\b[a-z]:[\\/]+users[\\/]+(?!public\b)[^\\/\s""'<>|:*?]+")]
    private static partial Regex WindowsFolder();

    [GeneratedRegex(@"(?<![\w.~-])/(?:Users|home)/(?!Shared\b)[^/\s""'<>|:*?]+")]
    private static partial Regex HomeFolder();

    [GeneratedRegex(@"(?i)\b[a-z0-9._%+-]+@[a-z0-9.-]+\.[a-z]{2,}\b")]
    private static partial Regex Email();

    [GeneratedRegex(@"\b(?:10\.\d{1,3}|192\.168|172\.(?:1[6-9]|2\d|3[01]))\.\d{1,3}\.\d{1,3}\b")]
    private static partial Regex LanAddress();

    [GeneratedRegex(@"(?i)\bbearer\s+[^\s,;&""']+")]
    private static partial Regex Bearer();

    [GeneratedRegex(@"\bhf_[A-Za-z0-9]{8,}")]
    private static partial Regex HuggingFaceToken();

    [GeneratedRegex(@"(?i)\b(?<key>password|passwd|secret|token|api[_-]?key|access[_-]?key)(?<sep>\s*[=:]\s*)[^\s,;&""']+")]
    private static partial Regex KeyValue();
}
