using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static class ResendConnectRelay
{
    private const string Host = "api.resend.com";
    private const int Port = 443;
    private const int ListenerPort = 18088;
    private static readonly SemaphoreSlim Slots = new SemaphoreSlim(16);

    private static void Main()
    {
        var listener = new TcpListener(IPAddress.Loopback, ListenerPort);
        listener.Start(24);
        try
        {
            while (true)
            {
                TcpClient client = listener.AcceptTcpClient();
                if (Slots.Wait(0))
                {
                    Task.Run(() => HandleAsync(client));
                }
                else
                {
                    client.Close();
                }
            }
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task HandleAsync(TcpClient input)
    {
        try
        {
            using (input)
            using (var output = new TcpClient())
            {
                NetworkStream downstream = input.GetStream();
                Task<string> reading = ReadRequestAsync(downstream);
                if (await Task.WhenAny(reading, Task.Delay(TimeSpan.FromSeconds(4))) != reading)
                {
                    return;
                }

                string request = await reading;
                if (request != "CONNECT api.resend.com:443 HTTP/1.1" &&
                    request != "CONNECT api.resend.com:443 HTTP/1.0")
                {
                    await ReplyAsync(downstream, "403 Forbidden");
                    return;
                }

                Task connecting = output.ConnectAsync(Host, Port);
                if (await Task.WhenAny(connecting, Task.Delay(TimeSpan.FromSeconds(8))) != connecting)
                {
                    return;
                }

                await connecting;
                await ReplyAsync(downstream, "200 Connection Established");
                NetworkStream upstream = output.GetStream();
                await Task.WhenAny(downstream.CopyToAsync(upstream), upstream.CopyToAsync(downstream));
            }
        }
        catch (IOException)
        {
        }
        catch (SocketException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            Slots.Release();
        }
    }

    private static Task ReplyAsync(NetworkStream downstream, string status)
    {
        byte[] reply = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\n\r\n");
        return downstream.WriteAsync(reply, 0, reply.Length);
    }

    private static async Task<string> ReadRequestAsync(NetworkStream stream)
    {
        byte[] header = new byte[4096];
        for (int length = 0; length < header.Length; length++)
        {
            if (await stream.ReadAsync(header, length, 1) == 0)
            {
                break;
            }
            if (length >= 3 &&
                header[length - 3] == 13 && header[length - 2] == 10 &&
                header[length - 1] == 13 && header[length] == 10)
            {
                int lineEnd = Array.IndexOf(header, (byte)13, 0, length);
                return Encoding.ASCII.GetString(header, 0, lineEnd);
            }
        }

        return string.Empty;
    }
}
