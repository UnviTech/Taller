using System.Net;
using System.Net.Sockets;

namespace Taller.Core.Sql;

/// <summary>
/// Comprueba si SQL Server responde sin necesitar usuario ni contraseña. No basta con abrir el
/// puerto: Docker lo tiene abierto aunque SQL Server esté todavía arrancando. Por eso se envía
/// el saludo inicial de su protocolo (PRELOGIN de TDS) y se espera la contestación.
/// </summary>
public static class SqlServerProbe
{
    private static readonly byte[] Prelogin =
    [
        0x12, 0x01, 0x00, 0x1A, 0, 0, 0, 0, // Cabecera: tipo PRELOGIN, último paquete, 26 bytes en total
        0x00, 0x00, 0x0B, 0x00, 0x06,       // Opción VERSION: empieza en el byte 11 y ocupa 6
        0x01, 0x00, 0x11, 0x00, 0x01,       // Opción ENCRYPTION: empieza en el byte 17 y ocupa 1
        0xFF,                               // Fin de las opciones
        0, 0, 0, 0, 0, 0,                   // Versión del cliente: sin indicar
        0x02,                               // Cifrado: no disponible (aquí no se envía nada privado)
    ];

    public static async Task<bool> IsListeningAsync(IPEndPoint address, CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            using var client = new TcpClient(address.AddressFamily);
            await client.ConnectAsync(address, timeout.Token).ConfigureAwait(false);
            var stream = client.GetStream();
            await stream.WriteAsync(Prelogin, timeout.Token).ConfigureAwait(false);
            var answer = new byte[1];
            // 0x04 es el tipo de paquete con el que contesta el servidor.
            return await stream.ReadAsync(answer, timeout.Token).ConfigureAwait(false) == 1 && answer[0] == 0x04;
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }
}
