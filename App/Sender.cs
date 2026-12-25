using System.Net.Http.Headers;

namespace WPiperSpeak;

/// <summary>Sends finished speech to an outgoing route.</summary>
internal static class Sender
{
    // Not redirected: that could take the key somewhere the user did not choose.
    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };

    public static async Task SendAsync(OutgoingRoute route, string name, byte[] wav, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, route.Url) { Content = new ByteArrayContent(wav) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        request.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileName = "speech.wav", FileNameStar = name + ".wav" };
        if (route.Key is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", route.Key);
        try
        {
            using var reply = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!reply.IsSuccessStatusCode) throw new HttpRequestException($"it answered {(int)reply.StatusCode} {reply.ReasonPhrase}");
        }
        catch (HttpRequestException ex) { throw new IOException($"Sending to {route.Name} failed: {ex.Message}", ex); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException($"Sending to {route.Name} failed: it took too long to answer."); }
    }
}
