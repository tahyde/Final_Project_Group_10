using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MyApp.Data;

/// <summary>
/// TEMPORARY persistence until SQL is connected: keeps rooms, prices,
/// reservations, and staff accounts in one JSON file (default
/// MyApp/App_Data/hotel-data.json, git-ignored) so data survives restarts.
/// Each store saves its own section; the whole file is rewritten atomically
/// (write a temp file, then swap it in) so a crash mid-save can't corrupt it.
/// Delete the file to reset to the seed data.
/// </summary>
public class JsonDataFile
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _sync = new();
    private readonly string _path;
    private readonly JsonObject _root;

    public JsonDataFile(IConfiguration configuration, IHostEnvironment environment, ILogger<JsonDataFile> logger)
    {
        var relativePath = configuration["Data:FilePath"] ?? "App_Data/hotel-data.json";
        _path = Path.GetFullPath(Path.Combine(environment.ContentRootPath, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

        if (File.Exists(_path))
        {
            try
            {
                _root = JsonNode.Parse(File.ReadAllText(_path)) as JsonObject ?? new JsonObject();
            }
            catch (JsonException ex)
            {
                // Refuse to start rather than start empty: an empty reservation
                // list would show booked rooms as available (double booking).
                throw new InvalidOperationException(
                    $"{_path} is not valid JSON. Fix it or delete it to start from the seed data.", ex);
            }
        }
        else
        {
            _root = new JsonObject();
        }

        logger.LogInformation("Hotel data file: {Path}", _path);
    }

    /// <summary>Returns the saved section, or default if it has never been saved.</summary>
    public T? Load<T>(string section)
    {
        lock (_sync)
        {
            var node = _root[section];
            return node is null ? default : node.Deserialize<T>(Options);
        }
    }

    /// <summary>Saves one section to disk. Throws if the write fails, so callers can skip their in-memory change.</summary>
    public void Save<T>(string section, T value)
    {
        lock (_sync)
        {
            var previous = _root[section]?.DeepClone();
            _root[section] = JsonSerializer.SerializeToNode(value, Options);
            try
            {
                WriteFile(_root.ToJsonString(Options));
            }
            catch
            {
                _root[section] = previous;
                throw;
            }
        }
    }

    private void WriteFile(string json)
    {
        var tempPath = _path + ".tmp";
        File.WriteAllText(tempPath, json);

        // OneDrive/antivirus can briefly lock the file; retry a few times.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(tempPath, _path, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(100 * attempt);
            }
        }
    }
}
