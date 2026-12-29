using Modelr.Client;
using Modelr.Core.Modules;

namespace Modelr.Cli;

/// <summary>Something typed that can't be understood. The message says what, and what would be right.</summary>
internal sealed class MistypedException(string message) : Exception(message);

/// <summary>
/// What was typed after <c>modelr make</c> and a module's name. Its options are the module's own inputs, which only the agent
/// knows, so they are read against its description and not declared anywhere here.
/// </summary>
internal sealed record MakeOptions
{
    public const string Times = "times", AiModel = "ai-model", SaveTo = "save-to", NoWait = "no-wait", Port = "port", Help = "help";

    /// <summary>Those every module has. No module's input can be called one of these.</summary>
    public static IReadOnlyList<string> Shared { get; } = [Times, AiModel, SaveTo, NoWait, Port, Help];

    /// <summary>By input, as typed. A prompt given several times is several prompts, one per line; so are several files, for an input that takes folders.</summary>
    public IReadOnlyDictionary<string, string> Values { get; private init; } = new Dictionary<string, string>();

    public string? Chosen(string shared) => _shared.GetValueOrDefault(shared);

    private Dictionary<string, string> _shared = [];

    public static MakeOptions Read(ModuleDescription module, IReadOnlyList<string> typed)
    {
        InputDescription? prompt = Making.PromptOf(module);
        Dictionary<string, string> values = [], shared = [];
        bool bare = false;
        for (int i = 0; i < typed.Count; i++)
        {
            string word = typed[i];
            if (!word.StartsWith("--", StringComparison.Ordinal))
            {
                if (prompt is null || bare || word.StartsWith('-'))
                    throw new MistypedException(prompt is null || word.StartsWith('-')
                        ? $"'{word}' isn't an option. Each starts with --, such as --{module.Inputs.FirstOrDefault()?.Id ?? Times}."
                        : $"Put quotes around the whole {prompt.Id}: \"{typed[i - 1]} {word} ...\"");
                bare = true;
                Add(prompt, word);
                continue;
            }
            string[] parts = word[2..].Split('=', 2);
            string name = parts[0];
            InputDescription? input = module.Inputs.FirstOrDefault(x => x.Id == name);
            if (input is null && !Shared.Contains(name))
                throw new MistypedException($"{module.Id} has no --{name}. It has: {string.Join(", ", module.Inputs.Select(x => x.Id).Concat(Shared).Select(x => "--" + x))}.");
            if (name is NoWait or Help)
            {
                shared[name] = "";
                continue;
            }
            string? value = parts.Length == 2 ? parts[1] : i + 1 < typed.Count && !typed[i + 1].StartsWith("--", StringComparison.Ordinal) ? typed[++i] : null;
            if (value is null)
                throw new MistypedException($"--{name} needs something after it. If that starts with --, write it as --{name}=...");
            if (input is not null)
                Add(input, value);
            else if (!shared.TryAdd(name, value))
                throw new MistypedException($"--{name} is there twice.");
        }
        return new() { Values = values, _shared = shared };

        void Add(InputDescription input, string value)
        {
            if ((input == prompt || input.Folders) && values.TryGetValue(input.Id, out string? before))
                values[input.Id] = before + "\n" + value;
            else if (!values.TryAdd(input.Id, value))
                throw new MistypedException($"--{input.Id} is there twice.");
        }
    }

    /// <summary>The port, needed before the module can be asked for and so before the rest can be read.</summary>
    public static int? PortIn(IReadOnlyList<string> typed)
    {
        for (int i = 0; i < typed.Count; i++)
        {
            string? value = typed[i] == "--" + Port ? typed.ElementAtOrDefault(i + 1) ?? "" : typed[i].StartsWith($"--{Port}=", StringComparison.Ordinal) ? typed[i][(Port.Length + 3)..] : null;
            if (value is not null)
                return int.TryParse(value, out int port) && port is > 0 and <= 65535 ? port : throw new MistypedException("The port should be from 1 to 65535.");
        }
        return null;
    }
}
