using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Modelr.Core.Modules;

namespace Modelr.Kit;

/// <summary>
/// Downloads a file and checks it before keeping it. A download that stops carries on from where it was, next time: some
/// model files are 20 GB.
/// </summary>
public static class Download
{
    private static readonly HttpClient Http = CreateClient();

    /// <param name="check">Says whether the finished file is the right one; it is deleted if not.</param>
    /// <param name="token">Sent to the site to show who is asking, if it needs that.</param>
    public static async Task FileAsync(IModuleContext context, Uri from, string to, Func<string, Task<bool>> check, CancellationToken cancellationToken,
        string? token = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        string partial = to + ".partial";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, from);
            long have = File.Exists(partial) ? new FileInfo(partial).Length : 0;
            if (have > 0)
                request.Headers.Range = new RangeHeaderValue(have, null);
            if (token is not null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using HttpResponseMessage response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new AccessDeniedException(response.StatusCode);
            if (!response.IsSuccessStatusCode)
                throw new ModuleFailedException($"The download from {from.Host} failed ({(int)response.StatusCode}). Try again later.");
            // The site may not carry on where it stopped; then it starts again.
            bool resuming = response.StatusCode == HttpStatusCode.PartialContent;
            long done = resuming ? have : 0;
            long? size = response.Content.Headers.ContentLength + done;
            await using (Stream source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var file = new FileStream(partial, resuming ? FileMode.Append : FileMode.Create))
            {
                byte[] buffer = new byte[1 << 20];
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    done += read;
                    if (size > 0)
                        context.Progress((int)(100 * done / size.Value));
                    await Bandwidth.UseAsync(read, cancellationToken).ConfigureAwait(false);
                }
            }
            if (!await check(partial).ConfigureAwait(false))
            {
                File.Delete(partial);
                throw new ModuleFailedException($"The download from {from.Host} was damaged or has changed. Nothing was kept.");
            }
            File.Move(partial, to, overwrite: true);
        }
        catch (HttpRequestException exception)
        {
            throw new ModuleFailedException($"The download from {from.Host} stopped: {exception.Message}. Set it up again to carry on.");
        }
    }

    public static Task FileAsync(IModuleContext context, Uri from, string to, string sha256, CancellationToken cancellationToken) =>
        FileAsync(context, from, to, path => HasSha256Async(path, sha256, cancellationToken), cancellationToken);

    public static async Task<bool> HasSha256Async(string path, string sha256, CancellationToken cancellationToken)
    {
        await using FileStream file = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false))
            .Equals(sha256, StringComparison.OrdinalIgnoreCase);
    }

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("modelr-agent");
        return http;
    }
}

/// <summary>The site wants to know who is asking, or that account may not have this.</summary>
public sealed class AccessDeniedException(HttpStatusCode status) : Exception($"Access denied ({(int)status}).");
