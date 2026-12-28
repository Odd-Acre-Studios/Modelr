using Modelr.Core.Diagnostics;

namespace Modelr.Client.Tests;

/// <summary>A log that keeps nothing.</summary>
internal sealed class Silent : IDiagSink
{
    public void Write(DiagLevel level, string scope, string message)
    {
    }
}
