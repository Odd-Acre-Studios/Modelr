using System.Text.RegularExpressions;
using Modelr.Core.Modules;
using Modelr.Kit;

namespace Modelr.Modules.VoiceDesign;

/// <summary>
/// A new voice from a description, as recordings to choose from. The one kept is the character's voice from then on:
/// Voice lines speaks in it, as describing it again would make a slightly different voice each time.
/// </summary>
public sealed class VoiceDesignModule : IModule
{
    // Enough speech for a voice to be copied from, and within the longest recording Voice lines takes.
    private const int ShortestWords = 60, LongestWords = 300;

    /// <summary>About ten seconds, with a statement, a question and a command, so the voice shows some range.</summary>
    private const string Words = "I have walked these roads for many years, and I have seen what waits in the dark. "
        + "Do you hear it calling? Stay close to the fire, and keep your blade near.";

    // The model files as they were on 2026-12-24.
    private static readonly HuggingFaceFiles Files = new("mlx-community/Qwen3-TTS-12Hz-1.7B-VoiceDesign-bf16", "7d3824abff87e49756bb0f83fb5411de75d160c4",
    [
        new("config.json", 5_232, "8a9be83c045ee9ab9d2e6609655f547b9291a070f5acae3428c3ff07a365de40"),
        new("generation_config.json", 245, "f1b90b4513f3b34c62851049e2492d7b4c5940daf1276f89c82b8ef04127f3aa"),
        new("merges.txt", 1_671_839, "599bab54075088774b1733fde865d5bd747cbcc7a547c5bc12610e874e26f5e3"),
        new("model.safetensors", 3_833_402_589, "96ae28bec2205ec0b5e0c750bea2b8a5deac4f14d33a8a25a5f753299486b70e"),
        new("model.safetensors.index.json", 32_458, "abf019e063dcc595d7aef7c9554d2806ffdc58746a7ac6238cb26177af8d431f"),
        new("preprocessor_config.json", 127, "efdde1022ea9d76928bf7a9cd53139138f5ba2e466e837f08f6105ab1af1c119"),
        new("speech_tokenizer/config.json", 2_336, "ee65bb901c876664ab8707c487157aa1a6ee57c65969b28fb5ec9dc211e68167"),
        new("speech_tokenizer/configuration.json", 76, "6bc26d64eb5024b4d1dab5a52371958b429256d6c9d59787f1f5294a54e0cebd"),
        new("speech_tokenizer/model.safetensors", 682_293_092, "836b7b357f5ea43e889936a3709af68dfe3751881acefe4ecf0dbd30ba571258"),
        new("speech_tokenizer/preprocessor_config.json", 234, "fcb3805e597e786d4067706e602f6688524640f8d3396790e2e09b5942fcbdfb"),
        new("tokenizer_config.json", 7_344, "dc3c31c3bdaedd5016382bb3cbe07323026775ad51f5a4fb564505992ae4a670"),
        new("vocab.json", 2_776_833, "ca10d7e9fb3ed18575dd1e277a2579c16d108e32f27439684afa0e10b1440910"),
    ], "Download Qwen3-TTS VoiceDesign, 4.5 GB, under the Apache 2.0 license");

    public ModuleDescription Description { get; } = new("voice-design", "Voice design",
    [
        new("prompt", "What the voice is like: age, tone, pace, accent and mood", InputType.Text) { Required = true },
        new("name", "File name", InputType.Name) { Required = true },
        new("words", "What it says, about 10 seconds. Voice lines copies its mood as well", InputType.Text) { Required = true, Default = Words },
        new("takes", "How many voices to choose from", InputType.Integer) { Default = "4", Min = 1, Max = 20 },
    ])
    {
        Makes = ["wav"],
        Sharing = Sharing.Beside,
        BesideNeedsBytes = 8_000_000_000,
        Models =
        [
            new("qwen3-tts-voice-design", "Qwen3-TTS VoiceDesign 1.7B")
            {
                About = "Alibaba's model for making up a voice from a description, with no recording of anyone.",
                Facts = [new("Size", Speech.Size(Files)), new("Makes", "WAV, 24 kHz mono"), new("License", "Apache 2.0"),
                    new("From", "mlx-community/Qwen3-TTS-12Hz-1.7B-VoiceDesign-bf16")],
            },
        ],
    };

    public IReadOnlyList<IRequirement> Requirements { get; } = [Uv.Current, Speech.Python, Speech.Ffmpeg];

    public IReadOnlyList<IRequirement> ModelRequirements(string model) => [Files];

    public async Task RunAsync(IModuleRun run, CancellationToken cancellationToken)
    {
        // On one line, as they are kept inside the recording.
        string words = Regex.Replace(run.Values.Text("words").Trim(), @"\s+", " ");
        if (words.Length is < ShortestWords or > LongestWords)
            throw new ModuleFailedException($"What it says has {words.Length} characters. It should be from {ShortestWords} to {LongestWords}, about 10 seconds.");
        IReadOnlyList<string> takes = await Speech.SpeakAsync(run, "Modelr.Modules.VoiceDesign.py",
            [Files.Folder(run), run.Values.Text("prompt"), words, $"{Random.Shared.Next(1_000_000)}"], (int)run.Values.Integer("takes"), cancellationToken)
            .ConfigureAwait(false);
        if (await Speech.KeepAsync(run, takes, Speech.Trim, cancellationToken, words).ConfigureAwait(false) == 0)
            throw new ModuleFailedException("No voice came out right. Try again, or describe it another way.");
    }
}
