using Modelr.Core.Modules;

namespace Modelr.Kit;

/// <summary>
/// Where things are installed, under the agent's tools folder. Each tool and version has its own folder, so modules that
/// need different versions of the same thing can't upset each other.
/// </summary>
public static class ToolFolders
{
    public static string Of(IModuleContext context, string tool, string version) => Path.Combine(context.ToolsFolder, tool, version);

    /// <summary>AI models, shared: they are stored by name and exact version, so sharing is safe and saves space.</summary>
    public static string Models(IModuleContext context) => Path.Combine(context.ToolsFolder, "models");

    public static string Cache(IModuleContext context) => Path.Combine(context.ToolsFolder, "cache");

    /// <summary>
    /// For any Python tool: keep everything in the tools folder, use only Pythons installed there, send nothing home,
    /// and ignore the user's own Python settings, which can break a tool in ways that are hard to see.
    /// </summary>
    public static Dictionary<string, string?> PythonEnvironment(IModuleContext context) => new()
    {
        ["UV_CACHE_DIR"] = Path.Combine(Cache(context), "uv"),
        ["UV_PYTHON_INSTALL_DIR"] = Path.Combine(context.ToolsFolder, "python"),
        ["UV_PYTHON_INSTALL_BIN"] = "0",
        ["UV_PYTHON_PREFERENCE"] = "only-managed",
        ["HF_HOME"] = Models(context),
        ["HF_HUB_DISABLE_TELEMETRY"] = "1",
        ["PYTHONPATH"] = null,
        ["PYTHONHOME"] = null,
        ["VIRTUAL_ENV"] = null,
        ["CONDA_PREFIX"] = null,
    };
}
