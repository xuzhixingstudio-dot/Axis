using System.Text.Json;
using System.Text.Json.Serialization;

namespace UniHub.Adapter.WebOsTv;

// The existing host reads ip/clientKey/certificateSha256. Keep that format for default-port TVs.
public sealed class WebOsConfigStore
{
    private sealed class Config
    {
        public required string Ip { get; init; }
        public string? Mac { get; init; }
        public int Port { get; init; } = 3001;
        public string? ClientKey { get; init; }
        public string? CertificateSha256 { get; init; }
        [JsonPropertyName("client-key")] public string? SsapKey { get; init; }
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        AllowDuplicateProperties = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 4
    };

    private readonly string directory;
    private readonly string file;

    public WebOsConfigStore() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UniHub")) { }

    public static WebOsConfigStore AtFile(string path) => new(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetFileName(path));

    internal WebOsConfigStore(string directory, string name = "tv.json")
    {
        this.directory = Path.GetFullPath(directory);
        file = Path.Combine(this.directory, name);
    }

    public Settings? Read()
    {
        CheckPath();
        try
        {
            using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length > 16384) throw new InvalidDataException("电视配置过大");
            var config = JsonSerializer.Deserialize<Config>(input, Json);
            if (config == null || config.ClientKey != null && config.SsapKey != null)
                throw new InvalidDataException("电视配置无效或有重复密钥");
            return new Settings(config.Ip, config.Port, config.ClientKey ?? config.SsapKey, config.CertificateSha256, config.Mac);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public void Save(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var config = new Config
        {
            Ip = settings.Endpoint.Host, Mac = settings.Mac, Port = settings.Endpoint.Port, ClientKey = settings.Key,
            CertificateSha256 = settings.Pin is null ? null : Convert.ToHexString(settings.Pin)
        };
        CheckPath();
        Directory.CreateDirectory(directory);
        CheckPath();
        var temp = Path.Combine(directory, $".tv-{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                JsonSerializer.Serialize(stream, config, Json);
                stream.Flush(flushToDisk: true);
            }
            CheckPath();
            RejectLink(temp);
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
            created = false;
        }
        finally
        {
            if (created)
            {
                CheckPath();
                RejectLink(temp);
                File.Delete(temp);
            }
        }
    }

    private void CheckPath()
    {
        var chain = new Stack<string>();
        for (var dir = new DirectoryInfo(directory); dir != null; dir = dir.Parent) chain.Push(dir.FullName);
        foreach (var ancestor in chain) RejectLink(ancestor);
        RejectLink(file);
    }

    private static void RejectLink(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new UnauthorizedAccessException("电视配置路径不允许重解析点");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }
}
