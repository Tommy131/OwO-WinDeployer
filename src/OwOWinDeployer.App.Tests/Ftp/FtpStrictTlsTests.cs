using System.Net;
using System.Net.Sockets;
using System.Text;
using Org.BouncyCastle.Tls;
using Org.BouncyCastle.Tls.Crypto.Impl.BC;
using Xunit;

namespace OwOWinDeployer.App.Tests.Ftp;

/// <summary>A client that, unlike Windows, treats a TLS stream ending without <c>close_notify</c> as cut off.</summary>
public sealed class FtpStrictTlsTests
{
    public static TheoryData<bool> Versions => new() { false, true };

    [Theory, MemberData(nameof(Versions))]
    public void ListDownloadUploadAndQuitEndTheirStreamsProperly(bool tls13)
    {
        using var site = new FtpTestSite("explicit");
        var content = Enumerable.Range(0, 300_000).Select(x => (byte)(x % 251)).ToArray();
        File.WriteAllBytes(Path.Combine(site.Home, "f.bin"), content);
        using var ftp = new StrictFtp(site.Port, tls13 ? ProtocolVersion.TLSv13 : ProtocolVersion.TLSv12);

        Assert.Contains("f.bin", Encoding.UTF8.GetString(ftp.Receive("MLSD")));
        Assert.Equal(content, ftp.Receive("RETR f.bin"));

        // Uploading, the client ends first. Closing only its half of the connection shows how the server ends its own.
        ftp.Send("STOR up.bin", content, endTls: false);
        Assert.Equal(content, File.ReadAllBytes(Path.Combine(site.Home, "up.bin")));
        ftp.Send("STOR up2.bin", content, endTls: true);
        Assert.Equal(content, File.ReadAllBytes(Path.Combine(site.Home, "up2.bin")));

        ftp.Quit();
    }

    [Fact]
    public async Task PlainFtpIsNotAffected()
    {
        using var site = new FtpTestSite();
        var content = new byte[100_000];
        Random.Shared.NextBytes(content);
        using var client = await site.ConnectAsync();

        await client.UploadFromAsync(new MemoryStream(content), "/p.bin", null, default);
        Assert.Contains(await client.ListAsync(default), x => x.Name == "p.bin" && x.Size == content.Length);
        var back = new MemoryStream();
        await client.DownloadToAsync("/p.bin", back, null, default);
        Assert.Equal(content, back.ToArray());
        await client.QuitAsync(default);
    }

    private sealed class StrictFtp : IDisposable
    {
        private readonly ProtocolVersion _version;
        private readonly TcpClient _tcp;
        private readonly Stream _control;

        public StrictFtp(int port, ProtocolVersion version)
        {
            _version = version;
            _tcp = Connect(port);
            var plain = _tcp.GetStream();
            Line(plain);
            plain.Write("AUTH TLS\r\n"u8);
            Expect("234", Line(plain));
            _control = Secure(plain).Stream;
            foreach (var (command, code) in new[] { ("PBSZ 0", "200"), ("PROT P", "200"), ("USER tester", "331"), ("PASS secret", "230"), ("TYPE I", "200") })
                Command(command, code);
        }

        private static TcpClient Connect(int port)
        {
            var tcp = new TcpClient { ReceiveTimeout = 15_000, SendTimeout = 15_000 };
            if (port != 0) tcp.Connect(IPAddress.Loopback, port);
            return tcp;
        }

        private TlsClientProtocol Secure(Stream raw)
        {
            var tls = new TlsClientProtocol(raw);
            tls.Connect(new AnyCertificate(_version));
            return tls;
        }

        private static void Expect(string code, string reply) => Assert.StartsWith(code, reply);

        private static string Line(Stream stream)
        {
            var line = new StringBuilder();
            for (int b; (b = stream.ReadByte()) >= 0 && b != '\n';) line.Append((char)b);
            return line.ToString().TrimEnd('\r');
        }

        private string Command(string command, string code)
        {
            _control.Write(Encoding.UTF8.GetBytes(command + "\r\n"));
            _control.Flush();
            var reply = Line(_control);
            Expect(code, reply);
            return reply;
        }

        private TcpClient Data(string command)
        {
            var port = int.Parse(Command("EPSV", "229").Split('|')[3]);
            var data = Connect(port);
            Command(command, "150");
            return data;
        }

        public byte[] Receive(string command)
        {
            using var data = Data(command);
            var tls = Secure(data.GetStream());
            var content = new MemoryStream();
            tls.Stream.CopyTo(content);   // throws TlsNoCloseNotifyException when the end was not announced
            Expect("226", Line(_control));
            return content.ToArray();
        }

        public void Send(string command, byte[] content, bool endTls)
        {
            using var data = Data(command);
            var stream = data.GetStream();
            var raw = new KeptOpen(stream);
            var tls = Secure(raw);
            tls.Stream.Write(content);
            tls.Stream.Flush();
            if (endTls)
            {
                tls.Close();
                data.Client.Shutdown(SocketShutdown.Send);
                var rest = new byte[4096];
                while (stream.Read(rest) > 0) { }   // leave nothing unread, or closing resets the connection
            }
            else
            {
                raw.Ended = true;   // the answering close_notify has nowhere to go
                data.Client.Shutdown(SocketShutdown.Send);
                tls.Stream.CopyTo(Stream.Null);
            }
            Expect("226", Line(_control));
        }

        public void Quit()
        {
            Command("QUIT", "221");
            Assert.Equal(-1, _control.ReadByte());
        }

        public void Dispose() => _tcp.Dispose();
    }

    private sealed class AnyCertificate(ProtocolVersion version) : DefaultTlsClient(new BcTlsCrypto())
    {
        protected override ProtocolVersion[] GetSupportedVersions() => version.Only();
        public override TlsAuthentication GetAuthentication() => new Trusting();

        private sealed class Trusting : TlsAuthentication
        {
            public void NotifyServerCertificate(TlsServerCertificate serverCertificate) { }
            public TlsCredentials? GetClientCredentials(CertificateRequest certificateRequest) => null;
        }
    }

    /// <summary>Lets TLS end without closing the connection under it.</summary>
    private sealed class KeptOpen(NetworkStream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public bool Ended { get; set; }
        public override void Write(byte[] buffer, int offset, int count) { if (!Ended) inner.Write(buffer, offset, count); }
        public override void Flush() => inner.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
