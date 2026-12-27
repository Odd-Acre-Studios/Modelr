using Modelr.Core.Health;

namespace Modelr.Core.Api;

/// <summary>One line of a report: what it is about, and how it is. Whatever shows it decides how it looks.</summary>
/// <param name="Percent">How full to draw a bar beside it, or null for none.</param>
public sealed record ReportLine(string Name, string Text, GaugeTone Tone = GaugeTone.Normal, double? Percent = null);
