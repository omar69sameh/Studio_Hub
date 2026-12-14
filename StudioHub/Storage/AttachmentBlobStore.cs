using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StudioHub;

/// <summary>
/// Stores attachment binary payloads as content-addressed files beside the JSON store
/// so saving project metadata does not re-serialize large Base64 blobs.
/// </summary>
internal sealed class AttachmentBlobStore
{
    private readonly string blobDirectory;
    private readonly ConcurrentDictionary<string, byte[]> cache = new(StringComparer.Ordinal);

    internal AttachmentBlobStore(string storeFilePath)
    {
        string baseDir = Path.GetDirectoryName(Path.GetFullPath(storeFilePath))!;
        blobDirectory = Path.Combine(baseDir, "attachments");
    }

    internal string SaveBlob(byte[] content)
    {
        string key = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        cache.TryAdd(key, content);

        string path = BlobPath(key);
        if (File.Exists(path))
            return key;

        Directory.CreateDirectory(blobDirectory);
        string tempPath = Path.Combine(blobDirectory, $".{key}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(tempPath, content);
            File.Move(tempPath, path, overwrite: false);
        }
        catch (IOException) when (File.Exists(path))
        {
            // Another writer already persisted the identical content-addressed blob.
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }

        return key;
    }

    internal byte[] LoadBlob(string key)
    {
        if (!IsValidKey(key))
            throw new InvalidDataException($"Invalid attachment blob key: {key}");

        return cache.GetOrAdd(key, static (blobKey, dir) =>
        {
            string path = Path.Combine(dir, $"{blobKey}.bin");
            if (!File.Exists(path))
                throw new InvalidDataException($"Missing attachment blob file: {blobKey}.bin");
            return File.ReadAllBytes(path);
        }, blobDirectory);
    }

    private string BlobPath(string key) => Path.Combine(blobDirectory, $"{key}.bin");

    private static bool IsValidKey(string key) =>
        key.Length == 64 && key.All(ch => ch is (>= '0' and <= '9') or (>= 'a' and <= 'f'));
}

internal sealed class BriefAttachmentJsonConverter(AttachmentBlobStore blobStore) : JsonConverter<BriefAttachment>
{
    public override BriefAttachment Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException("Expected object for BriefAttachment.");

        string? name = null;
        string? blobKey = null;
        byte[]? inlineContent = null;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
                break;

            if (reader.TokenType != JsonTokenType.PropertyName)
                throw new JsonException("Expected property name in BriefAttachment.");

            string property = reader.GetString()!;
            reader.Read();

            switch (property)
            {
                case nameof(BriefAttachment.Name):
                    name = reader.GetString();
                    break;
                case "BlobKey":
                    blobKey = reader.GetString();
                    break;
                case nameof(BriefAttachment.Content):
                    inlineContent = reader.TokenType == JsonTokenType.Null ? null : reader.GetBytesFromBase64();
                    break;
                default:
                    reader.Skip();
                    break;
            }
        }

        byte[] content = blobKey is { Length: > 0 }
            ? blobStore.LoadBlob(blobKey)
            : inlineContent ?? [];

        return new BriefAttachment(name ?? string.Empty, content);
    }

    public override void Write(Utf8JsonWriter writer, BriefAttachment value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString(nameof(BriefAttachment.Name), value.Name);
        if (value.Content.Length > 0)
            writer.WriteString("BlobKey", blobStore.SaveBlob(value.Content));
        else
            writer.WriteBase64String(nameof(BriefAttachment.Content), value.Content);
        writer.WriteEndObject();
    }
}
