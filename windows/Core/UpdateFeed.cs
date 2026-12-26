using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace MdClip;

public sealed record UpdateInfo(string Version, string Architecture, string Sha256);

// Der Schlüssel kommt aus dem installierten Paket. Der Feed darf weder eine
// andere Download-Domain noch Kommandozeilenargumente für Setup vorgeben.
public sealed class UpdateFeed
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromMinutes(5) };
    private readonly Uri root;
    private readonly RSAParameters publicKey;
    public static string Architecture => RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();

    public UpdateFeed(string directory, bool requireHttps = false)
    {
        string pem = File.ReadAllText(Path.Combine(directory, "update-public.pem")).Trim();
        if (!PemEncoding.TryFind(pem, out var fields) || pem[fields.Location] != pem ||
            pem[fields.Label] != "PUBLIC KEY")
            throw new InvalidDataException(UiText.Pick("Öffentlicher Update-Schlüssel fehlt.", "Missing public update key."));
        using var verifier = RSA.Create();
        byte[] der = Convert.FromBase64String(pem[fields.Base64Data]);
        verifier.ImportSubjectPublicKeyInfo(der, out int consumed);
        if (consumed != der.Length || verifier.KeySize < 2048)
            throw new InvalidDataException(UiText.Pick("Ungültiger RSA-Schlüssel.", "Invalid RSA key."));
        publicKey = verifier.ExportParameters(false);
        root = new Uri(File.ReadAllText(Path.Combine(directory, "update-url.txt")).Trim(), UriKind.Absolute);
        if ((root.Scheme != Uri.UriSchemeHttps && !(root.IsFile && !root.IsUnc && !requireHttps)) ||
            !root.IsWellFormedOriginalString() || root.Query.Length != 0 || root.Fragment.Length != 0 || root.UserInfo.Length != 0 ||
            !root.AbsolutePath.EndsWith('/'))
            throw new InvalidDataException(UiText.Pick("Ungültige Updatequelle.", "Invalid update source."));
    }

    private async Task Fetch(string name, Stream target, long limit)
    {
        var url = new Uri(root, name);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        using var source = url.IsFile ? (Stream)File.OpenRead(url.LocalPath)
            : await Client.GetStreamAsync(url, timeout.Token);
        byte[] buffer = new byte[81920];
        int n;
        while ((n = await source.ReadAsync(buffer, timeout.Token)) > 0)
        {
            if ((limit -= n) < 0) throw new InvalidDataException(UiText.Pick("Update zu groß.", "Update too large."));
            await target.WriteAsync(buffer.AsMemory(0, n), timeout.Token);
        }
    }

    public async Task<UpdateInfo?> Check(Version installed)
    {
        using var manifest = new MemoryStream();
        using var signature = new MemoryStream();
        string file = $"md-clip-{Architecture}.json";
        await Fetch(file, manifest, 16384);
        await Fetch(file + ".sig", signature, 1024);
        using var verifier = RSA.Create();
        verifier.ImportParameters(publicKey);
        if (!verifier.VerifyData(manifest.ToArray(), signature.ToArray(),
                HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new InvalidDataException(UiText.Pick("Update-Signatur ungültig.", "Invalid update signature."));
        var info = JsonSerializer.Deserialize<UpdateInfo>(manifest.ToArray());
        if (info == null || info.Architecture != Architecture || !Version.TryParse(info.Version, out var version)
            || version.ToString() != info.Version || version.Build < 0 || version.Revision >= 0
            || info.Sha256 is not { Length: 64 } || !info.Sha256.All(Uri.IsHexDigit))
            throw new InvalidDataException(UiText.Pick("Update-Metadaten ungültig.", "Invalid update metadata."));
        return version > installed ? info : null;
    }

    public async Task<string> Download(UpdateInfo info, string destination)
    {
        string name = $"md-clip-{info.Version}-windows-{Architecture}-setup.exe";
        string path = Path.Combine(destination, name);
        await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        try
        {
            await Fetch(name, target, 512L * 1024 * 1024);
            target.Position = 0;
            if (!CryptographicOperations.FixedTimeEquals(await SHA256.HashDataAsync(target), Convert.FromHexString(info.Sha256)))
                throw new InvalidDataException(UiText.Pick("Update-Prüfsumme ungültig.", "Invalid update checksum."));
            return path;
        }
        catch
        {
            await target.DisposeAsync();
            File.Delete(path);
            throw;
        }
    }
}
