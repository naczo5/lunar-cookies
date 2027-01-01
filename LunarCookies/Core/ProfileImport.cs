using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace LunarCookies.Core;

internal sealed record ProfileIdentity(string Name, string Uuid, bool Offline);

/// <summary>Reads profile identities only. No account data is authenticated during import.</summary>
internal static class ProfileImport
{
    internal const int MaxFileBytes = 8 * 1024 * 1024;
    internal const int MaxProfiles = 10000;
    internal const string ModFile = "accounts_v1.do_not_send_to_anyone";

    internal static bool IsListFile(string path) =>
        Path.GetFileName(path).Equals(ModFile, StringComparison.OrdinalIgnoreCase)
        || Path.GetExtension(path).ToLowerInvariant() is ".txt" or ".csv" or ".json" or ".ias";

    internal static (List<ProfileIdentity> Profiles, int Rejected) ReadBatch(IEnumerable<string> paths, CancellationToken ct)
    {
        var profiles = new List<ProfileIdentity>();
        int rejected = 0;
        var options = new EnumerationOptions { RecurseSubdirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Hidden };
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();
            if (Directory.Exists(path))
            {
                foreach (var entry in Directory.EnumerateFiles(path, "*", options).Where(IsListFile))
                {
                    files.Add(entry);
                    if (files.Count > 500) throw new InvalidDataException("Choose up to 500 profile files at once.");
                }
            }
            else if (IsListFile(path)) files.Add(path);
            else rejected++;
        }
        if (files.Count > 500) throw new InvalidDataException("Choose up to 500 profile files at once.");
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var entries = Read(file);
                if (profiles.Count + entries.Count > MaxProfiles)
                {
                    rejected++;
                    continue;
                }
                profiles.AddRange(entries);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                    or JsonException or InvalidOperationException or DecoderFallbackException)
            {
                rejected++;
            }
        }
        return (profiles, rejected);
    }

    internal static List<ProfileIdentity> Read(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length > MaxFileBytes) throw new InvalidDataException("Profile file exceeds 8 MiB.");
        if (Path.GetFileName(path).Equals(ModFile, StringComparison.OrdinalIgnoreCase)
            || Path.GetExtension(path).Equals(".ias", StringComparison.OrdinalIgnoreCase))
            return ReadMod(file);
        using var reader = new StreamReader(file, new UTF8Encoding(false, true));
        return ReadText(reader.ReadToEnd());
    }

    private static ProfileIdentity Identity(string name, string? uuid, bool offline)
    {
        name = name.Trim();
        if (!OfflineAccount.IsValidName(name))
            throw new InvalidDataException("Expected a Minecraft username (3–16 letters, numbers or underscores).");
        if (offline)
            return new(name, OfflineAccount.ComputeOfflineUuid(name).Replace("-", ""), true);
        if (!Guid.TryParse(uuid, out Guid id) || id == Guid.Empty)
            throw new InvalidDataException("Microsoft profiles require a valid Minecraft UUID.");
        return new(name, id.ToString("N"), false);
    }

    internal static List<ProfileIdentity> ReadText(string input)
    {
        string text = input.TrimStart('\uFEFF').Trim();
        if (text.Length > MaxFileBytes) throw new InvalidDataException("Profile list too large.");
        var result = new List<ProfileIdentity>();
        void Add(ProfileIdentity profile)
        {
            if (result.Count >= MaxProfiles) throw new InvalidDataException("Too many profiles.");
            result.Add(profile);
        }

        if (text.StartsWith('[') || text.StartsWith('{'))
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object &&
                (root.TryGetProperty("accounts", out var items) || root.TryGetProperty("profiles", out items)))
                root = items;
            if (root.ValueKind == JsonValueKind.Array)
                foreach (var item in root.EnumerateArray()) Add(ReadJson(item));
            else
                Add(ReadJson(root));
        }
        else
        {
            foreach (string line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith('#') || line.Equals("name,uuid", StringComparison.OrdinalIgnoreCase)) continue;
                string[] fields = line.Split(',', StringSplitOptions.TrimEntries);
                if (fields.Length > 2) throw new InvalidDataException("Expected one name or name,uuid per line.");
                Add(Identity(fields[0], fields.ElementAtOrDefault(1), fields.Length == 1));
            }
        }
        if (result.Count == 0) throw new InvalidDataException("No profiles found.");
        return result;
    }

    private static ProfileIdentity ReadJson(JsonElement item)
    {
        if (item.ValueKind == JsonValueKind.String) return Identity(item.GetString()!, null, true);
        if (item.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid profile entry.");
        string? Value(string key) => item.TryGetProperty(key, out var value) ? value.GetString() : null;
        string? id = Value("uuid") ?? Value("id");
        string? kind = (Value("source") ?? Value("type"))?.ToLowerInvariant();
        bool offline = kind == "offline" || (kind == null && id == null && item.EnumerateObject().Count() == 1);
        return Identity(Value("name") ?? Value("username") ?? "", id, offline);
    }

    // Modern CookieIAS uses Java DataOutput and zlib. Usernames and type names
    // are ASCII. Skip optional skin metadata and opaque login blocks without decoding them.
    internal static List<ProfileIdentity> ReadMod(Stream input)
    {
        using var z = new ZLibStream(input, CompressionMode.Decompress, leaveOpen: true);
        int remaining = 32 * 1024 * 1024;
        void Read(Span<byte> buffer)
        {
            remaining -= buffer.Length;
            if (remaining < 0) throw new InvalidDataException("Expanded profile list too large.");
            z.ReadExactly(buffer);
        }
        int Short()
        {
            Span<byte> value = stackalloc byte[2];
            Read(value);
            return BinaryPrimitives.ReadUInt16BigEndian(value);
        }
        bool Flag()
        {
            Span<byte> value = stackalloc byte[1];
            Read(value);
            return value[0] != 0;
        }
        string Label()
        {
            int length = Short();
            if (length > 64) throw new InvalidDataException("Invalid profile label.");
            Span<byte> bytes = stackalloc byte[length];
            Read(bytes);
            return Encoding.ASCII.GetString(bytes);
        }
        void Skip(int length)
        {
            Span<byte> scratch = stackalloc byte[512];
            while (length > 0)
            {
                int count = Math.Min(length, scratch.Length);
                Read(scratch[..count]);
                length -= count;
            }
        }

        int count = Short();
        if (count is 0 or > MaxProfiles) throw new InvalidDataException("Invalid profile count.");
        var profiles = new List<ProfileIdentity>(count);
        Span<byte> uuid = stackalloc byte[16];
        for (int i = 0; i < count; i++)
        {
            string type = Label();
            switch (type)
            {
                case "ias:offline_v1":
                case "ias:offline_v2":
                case "ias:offline_v4":
                    profiles.Add(Identity(Label(), null, true));
                    if (type != "ias:offline_v1" && Flag()) Skip(16);
                    break;
                case "ias:microsoft_v1":
                case "ias:microsoft_v4":
                    Skip(1);
                    Read(uuid);
                    profiles.Add(Identity(Label(), Convert.ToHexString(uuid), false));
                    Skip(Short());
                    if (type == "ias:microsoft_v4") { Skip(1); Skip(Short()); }
                    break;
                default:
                    throw new InvalidDataException("Unsupported CookieIAS record type.");
            }
            if (type.EndsWith("_v4", StringComparison.Ordinal)) { Skip(Short()); Skip(Short()); }
        }
        if (z.ReadByte() != -1) throw new InvalidDataException("Unexpected data after the profile list.");
        return profiles;
    }
}
