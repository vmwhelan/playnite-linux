using System;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.UI.Services
{
    /// <summary>
    /// One Playnite per user data folder, as upstream: a second start (a desktop shortcut,
    /// the app menu) hands its request to the running one over a Unix socket and exits.
    /// Requests are one line: "show" or "start &lt;game id&gt;".
    /// </summary>
    public sealed class SingleInstance : IDisposable
    {
        private readonly string socketPath;
        private Socket listener;
        private CancellationTokenSource cancel;

        public event Action<string> RequestReceived;

        public SingleInstance(string userDataDir)
        {
            var runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
            if (string.IsNullOrWhiteSpace(runtime) || !Directory.Exists(runtime))
            {
                runtime = Path.GetTempPath();
            }

            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(userDataDir ?? "default"))))[..12].ToLowerInvariant();
            socketPath = Path.Combine(runtime, $"playnite-linux-{key}.sock");
        }

        public string SocketPath => socketPath;

        /// <summary>Sends a request to a running Playnite; false if none is running.</summary>
        public bool TrySend(string request)
        {
            if (!File.Exists(socketPath))
            {
                return false;
            }

            try
            {
                using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                socket.Connect(new UnixDomainSocketEndPoint(socketPath));
                socket.Send(Encoding.UTF8.GetBytes(request + "\n"));
                return true;
            }
            catch (SocketException)
            {
                return false; // a socket file left by a crash
            }
        }

        /// <summary>
        /// Sends a request and reads the running Playnite's one-line reply: null if none is running, an empty string
        /// if it didn't answer.
        /// </summary>
        public string Ask(string request)
        {
            if (!File.Exists(socketPath))
            {
                return null;
            }

            try
            {
                using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                socket.Connect(new UnixDomainSocketEndPoint(socketPath));
                socket.Send(Encoding.UTF8.GetBytes(request + "\n"));
                socket.ReceiveTimeout = 3000;
                var buffer = new byte[256];
                try
                {
                    var length = socket.Receive(buffer);
                    return Encoding.UTF8.GetString(buffer, 0, length).Trim();
                }
                catch (SocketException)
                {
                    return string.Empty;
                }
            }
            catch (SocketException)
            {
                return null;
            }
        }

        /// <summary>The reply to a request that needs one (<see cref="Ask"/>); null for none.</summary>
        public Func<string, string> ReplyTo { get; set; } = request =>
            request == "gamescope" ? (Playnite.Linux.Gamescope.IsInside ? "stay" : "exit") : null;

        /// <summary>Whether a Playnite is listening (connects without sending anything).</summary>
        public bool IsRunning()
        {
            if (!File.Exists(socketPath))
            {
                return false;
            }

            try
            {
                using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                socket.Connect(new UnixDomainSocketEndPoint(socketPath));
                return true;
            }
            catch (SocketException)
            {
                return false;
            }
        }

        /// <summary>Waits for the running Playnite to exit (a backup handover); false if it's still running.</summary>
        public bool WaitForExit(TimeSpan timeout)
        {
            var until = DateTime.UtcNow + timeout;
            while (IsRunning())
            {
                if (DateTime.UtcNow > until)
                {
                    return false;
                }

                Thread.Sleep(200);
            }

            return true;
        }

        /// <summary>Starts listening for requests from later starts.</summary>
        public void Listen()
        {
            try
            {
                if (File.Exists(socketPath))
                {
                    File.Delete(socketPath);
                }

                listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                listener.Bind(new UnixDomainSocketEndPoint(socketPath));
                File.SetUnixFileMode(socketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                listener.Listen(4);
            }
            catch (Exception e) when (e is SocketException or IOException or UnauthorizedAccessException)
            {
                Playnite.SDK.LogManager.GetLogger().Warn($"Can't listen for other starts: {e.Message}");
                listener?.Dispose();
                listener = null;
                return;
            }

            cancel = new CancellationTokenSource();
            _ = Task.Run(() => AcceptLoop(cancel.Token));
        }

        private async Task AcceptLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var client = await listener.AcceptAsync(token);
                    var buffer = new byte[1024];
                    var length = await client.ReceiveAsync(buffer, SocketFlags.None, token);
                    var request = Encoding.UTF8.GetString(buffer, 0, length).Trim();
                    if (request.Length > 0)
                    {
                        if (ReplyTo?.Invoke(request) is string reply)
                        {
                            await client.SendAsync(Encoding.UTF8.GetBytes(reply + "\n"), SocketFlags.None, token);
                        }

                        RequestReceived?.Invoke(request);
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (SocketException)
                {
                }
            }
        }

        public void Dispose()
        {
            cancel?.Cancel();
            listener?.Dispose();
            if (listener != null && File.Exists(socketPath))
            {
                try
                {
                    File.Delete(socketPath);
                }
                catch (IOException)
                {
                }
            }
        }
    }
}
