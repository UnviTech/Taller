namespace Taller.Core.Projects;

/// <summary>Comprueba si un proyecto web contesta.</summary>
public static class WebProbe
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        // Solo se llama a direcciones de este equipo, y el certificado de desarrollo puede no ser de confianza.
        SslOptions = { RemoteCertificateValidationCallback = (_, _, _, _) => true },
    })
    {
        Timeout = TimeSpan.FromSeconds(5),
    };

    /// <summary>Cualquier respuesta vale, también un 404. HEAD evita que tenga que preparar una página entera.</summary>
    public static async Task<bool> IsRespondingAsync(Uri url, CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, url);
            using var response = await Client.SendAsync(request, ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return false;
        }
    }
}
