using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Cadence.Core.Models;

/// <summary>Something loaded from the network: not asked for yet, loading, loaded or failed.</summary>
public abstract record LoadState<T>
{
    public sealed record Idle : LoadState<T>;
    public sealed record Loading : LoadState<T>;
    public sealed record Loaded(T Value) : LoadState<T>;
    public sealed record Failed(AppError Error) : LoadState<T>;

    public T? ValueOrDefault => this is Loaded loaded ? loaded.Value : default;
    public bool IsLoaded => this is Loaded;
}

/// <summary>A class whose properties the UI watches.</summary>
public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, string[]? alsoChanged = null, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        foreach (var other in alsoChanged ?? []) OnPropertyChanged(other);
        return true;
    }

    protected void OnPropertyChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
