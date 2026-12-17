using System.Security.Cryptography;
using Modelr.Core.Modules;

namespace Modelr.Kit;

/// <summary>Downloads a file and checks it against its known checksum. A file that doesn't match is never kept.</summary>
public static class Download
{
    private static readonly HttpClient Http = CreateClient();

    public static async Task FileAsync(IModuleContext context, Uri from, string to, string sha256, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        string partial = to + ".partial";
        try
        {
            using HttpResponseMessage response = await Http.GetAsync(from, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new ModuleFailedException($"The download from {from.Host} failed ({(int)response.StatusCode}). Try again later.");
            long? size = response.Content.Headers.ContentLength;
            await using (Stream source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (FileStream file = File.Create(partial))
            {
                byte[] buffer = new byte[1 << 20];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    done += read;
                    if (size > 0)
                        context.Progress((int)(100 * done / size.Value));
                }
            }
            await using (FileStream file = File.OpenRead(partial))
            {
                string actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false));
                if (!actual.Equals(sha256, StringComparison.OrdinalIgnoreCase))
                    throw new ModuleFailedException($"The download from {from.Host} was damaged or has changed. Nothing was installed.");
            }
            File.Move(partial, to, overwrite: true);
        }
        catch (HttpRequestException exception)
        {
            throw new ModuleFailedException($"The download from {from.Host} failed: {exception.Message}");
        }
        finally
        {
            File.Delete(partial);
        }
    }

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("modelr-agent");
        return http;
    }
}
