using GlueFormsCore.Plugins.EmbeddedPlugins.AboutPlugin;
using Shouldly;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace GlueUnitTests.AboutPlugin;

public class DownloadWithProgressTests
{
    [Fact]
    public async Task DownloadWithProgress_ShouldLeaveAnExtractableZip_WhenALargerEarlierDownloadExists()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(directory);

        try
        {
            var destination = Path.Combine(directory, "GlueDailyBuild.zip");
            File.WriteAllBytes(destination, CreateZip(firstEntrySize: 60_000));
            var newZip = CreateZip(firstEntrySize: 50_000);

            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var serving = ServeOnceAsync(listener, newZip);

            var succeeded = await AboutViewModel.DownloadWithProgress(
                $"http://127.0.0.1:{port}/GlueDailyBuild.zip", destination, _ => { }, _ => { });
            await serving;

            succeeded.ShouldBeTrue();
            var extracted = Path.Combine(directory, "extracted");
            ZipFile.ExtractToDirectory(destination, extracted);
            new FileInfo(Path.Combine(extracted, "0.bin")).Length.ShouldBe(50_000);
            new FileInfo(destination).Length.ShouldBe(newZip.Length);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static byte[] CreateZip(int firstEntrySize)
    {
        var random = new Random(1);
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            for (var i = 0; i < 3; i++)
            {
                var bytes = new byte[i == 0 ? firstEntrySize : 20_000];
                random.NextBytes(bytes);
                using var entry = archive.CreateEntry($"{i}.bin").Open();
                entry.Write(bytes);
            }
        }
        return stream.ToArray();
    }

    private static async Task ServeOnceAsync(TcpListener listener, byte[] body)
    {
        using var client = await listener.AcceptTcpClientAsync();
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) { }

        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            $"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
        await stream.WriteAsync(body);
    }
}
