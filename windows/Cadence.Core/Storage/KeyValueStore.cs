using System.Text.Json;
using System.Text.Json.Nodes;

namespace Cadence.Core.Storage;

/// <summary>Where the app keeps what it saves: small named stores of settings and caches, and files.</summary>
public interface IStorage
{
    /// <summary>The store called <paramref name="name"/>, the same one each time.</summary>
    IKeyValueStore KeyValueStore(string name);

    /// <summary>The app's own folder for files that should last, such as downloads.</summary>
    string FilesDirectory { get; }
}

/// <summary>Values saved under string keys, written straight away.</summary>
public interface IKeyValueStore
{
    string? GetString(string key);
    void PutString(string key, string value);
    bool GetBoolean(string key, bool fallback);
    void PutBoolean(string key, bool value);
    double? GetDouble(string key);
    void PutDouble(string key, double value);
    void Remove(string key);
    /// <summary>Every number saved, by key.</summary>
    IReadOnlyDictionary<string, double> Doubles();
    /// <summary>Several changes at once, saved together.</summary>
    void Edit(Action<IKeyValueStore> changes);
}

/// <summary>Stores kept as JSON files in a folder: <c>{folder}\{name}.json</c>.</summary>
public sealed class FileStorage(string directory) : IStorage
{
    private readonly Dictionary<string, JsonFileStore> _stores = [];

    public string FilesDirectory { get; } = directory;

    public IKeyValueStore KeyValueStore(string name)
    {
        lock (_stores)
        {
            if (!_stores.TryGetValue(name, out var store))
            {
                store = new JsonFileStore(Path.Combine(FilesDirectory, name + ".json"));
                _stores[name] = store;
            }
            return store;
        }
    }
}

/// <summary>One store as a JSON object in a file. Writes go to a temporary file first, so a crash
/// never leaves half a file. A file that can't be read starts the store empty.</summary>
public sealed class JsonFileStore : IKeyValueStore
{
    private readonly string _path;
    private readonly JsonObject _values;
    private readonly object _lock = new();
    private int _editDepth;

    public JsonFileStore(string path)
    {
        _path = path;
        try
        {
            _values = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? [] : [];
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            _values = [];
        }
    }

    public string? GetString(string key)
    {
        lock (_lock) return _values[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    }

    public void PutString(string key, string value) => Change(() => _values[key] = value);

    public bool GetBoolean(string key, bool fallback)
    {
        lock (_lock) return _values[key] is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : fallback;
    }

    public void PutBoolean(string key, bool value) => Change(() => _values[key] = value);

    public double? GetDouble(string key)
    {
        lock (_lock) return _values[key] is JsonValue value && value.TryGetValue<double>(out var number) ? number : null;
    }

    public void PutDouble(string key, double value) => Change(() => _values[key] = value);

    public void Remove(string key) => Change(() => _values.Remove(key));

    public IReadOnlyDictionary<string, double> Doubles()
    {
        lock (_lock)
        {
            var numbers = new Dictionary<string, double>();
            foreach (var (key, node) in _values)
            {
                if (node is JsonValue value && value.GetValueKind() == JsonValueKind.Number) numbers[key] = value.GetValue<double>();
            }
            return numbers;
        }
    }

    public void Edit(Action<IKeyValueStore> changes)
    {
        lock (_lock)
        {
            _editDepth += 1;
            try { changes(this); }
            finally { _editDepth -= 1; }
            if (_editDepth == 0) Save();
        }
    }

    private void Change(Action change)
    {
        lock (_lock)
        {
            change();
            if (_editDepth == 0) Save();
        }
    }

    private void Save()
    {
        // Losing a setting must never break the app, so failures are ignored.
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var partial = _path + ".part";
            File.WriteAllText(partial, _values.ToJsonString());
            File.Move(partial, _path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }
}
