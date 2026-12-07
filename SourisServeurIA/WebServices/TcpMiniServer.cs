using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace SourisServeurIA.WebServices
{
    public sealed class FromServerReceivedEventArgs : EventArgs
    {
        public FromServerReceivedEventArgs(IReadOnlyList<FromServer> items, string clientEndpoint)
        {
            Items = items;
            ClientEndpoint = clientEndpoint;
        }

        public IReadOnlyList<FromServer> Items { get; }
        public string ClientEndpoint { get; }
    }

    public class TcpMiniServer : IAsyncDisposable
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private Task? _acceptLoopTask;
        private readonly object _activeClientLock = new();
        private StreamWriter? _activeClientWriter;

        public event EventHandler<FromServerReceivedEventArgs>? FromServerReceived;

        public TcpMiniServer(IPAddress address, int port)
        {
            _listener = new TcpListener(address, port);
        }

        public void Start()
        {
            _listener.Start();
            _acceptLoopTask = AcceptClientsAsync(_cts.Token);
            Console.WriteLine($"AiServer listening on {_listener.LocalEndpoint}...");
        }

        private void OnFromServerReceived(IReadOnlyList<FromServer> items, string clientEndpoint)
        {
            FromServerReceived?.Invoke(this, new FromServerReceivedEventArgs(items, clientEndpoint));
        }

        public async Task SendToServerAsync(ToServer payload, CancellationToken cancellationToken = default)
        {
            StreamWriter? writer;
            lock (_activeClientLock)
            {
                writer = _activeClientWriter;
            }

            if (writer is null)
            {
                Console.WriteLine("No connected client to send ToServer to.");
                return;
            }

            var options = new JsonSerializerOptions
            {
                WriteIndented = false,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };

            string jsonLine = JsonSerializer.Serialize(payload, options);
            Console.WriteLine($"sending this json to server `{jsonLine}`");
            await writer.WriteLineAsync(jsonLine.AsMemory(), cancellationToken);
        }

        public async Task SendDecisionsBatchAsync(IReadOnlyList<List<Decision>> decisionsPerSession, CancellationToken cancellationToken = default)
        {
            StreamWriter? writer;
            lock (_activeClientLock)
            {
                writer = _activeClientWriter;
            }

            if (writer is null)
            {
                Console.WriteLine("No connected client to send decisions batch to.");
                return;
            }

            var options = new JsonSerializerOptions
            {
                WriteIndented = false,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };

            string jsonLine = JsonSerializer.Serialize(decisionsPerSession, options);
            Console.WriteLine($"sending this json to server `{jsonLine}`");
            await writer.WriteLineAsync(jsonLine.AsMemory(), cancellationToken);
        }

        private async Task AcceptClientsAsync(CancellationToken cancellationToken)
        {
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    TcpClient client = await _listener.AcceptTcpClientAsync(cancellationToken);
                    _ = HandleClientAsync(client, cancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown
            }
            catch (SocketException ex) when (cancellationToken.IsCancellationRequested)
            {
                // Listener stopped during shutdown
                Console.WriteLine($"AiServer stopped: {ex.Message}");
            }
        }

        private async Task HandleClientAsync(TcpClient client, CancellationToken cancellationToken)
        {
            using var _ = client;
            using NetworkStream stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            using var writer = new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true };

            lock (_activeClientLock)
            {
                _activeClientWriter = writer;
            }

            string clientEndpoint = client.Client.RemoteEndPoint?.ToString() ?? "unknown";
            Console.WriteLine($"Client connected: {clientEndpoint}");

            try
            {
                await LoopListenToSimServer(reader, writer, clientEndpoint, cancellationToken);
            }
            catch (OperationCanceledException e)
            {
                // Shutting down
                Console.WriteLine("OperationCanceledException: " + e.ToString());
            }
            catch (IOException e)
            {
                // Client disconnected abruptly
                Console.WriteLine("IOEXCEPTION: " + e.ToString());
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Client error ({clientEndpoint}): {ex.Message}");
            }
            finally
            {
                Console.WriteLine($"Client disconnected: {clientEndpoint}");
                lock (_activeClientLock)
                {
                    if (ReferenceEquals(_activeClientWriter, writer))
                    {
                        _activeClientWriter = null;
                    }
                }
            }
        }

        private async Task LoopListenToSimServer(StreamReader reader, StreamWriter writer, string clientEndpoint, CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                string? line = await reader.ReadLineAsync(cancellationToken);
                if (line is null)
                {
                    break;
                }

                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    List<FromServer>? received =
                        JsonSerializer.Deserialize<List<FromServer>>(line, JsonOptions);

                    if (received is null || received.Count == 0)
                    {
                        // TODO send error to client
                    }
                    else
                    {
                        Console.WriteLine("emitting on received event !");
                        OnFromServerReceived(received, clientEndpoint);
                        // TODO send success to client
                    }
                }
                catch (JsonException ex)
                {
                    Console.WriteLine("JsonException: " + ex.ToString());
                    // TODO send error to client
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _cts.CancelAsync();
            _listener.Stop();

            if (_acceptLoopTask is not null)
            {
                try
                {
                    await _acceptLoopTask;
                }
                catch (OperationCanceledException)
                {
                    // Expected on cancellation
                }
            }

            _cts.Dispose();
        }
    }
}
