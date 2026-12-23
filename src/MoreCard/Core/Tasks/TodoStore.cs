using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using MoreCard.Core.Storage;

namespace MoreCard.Core.Tasks;

internal sealed record TodoEntry(Guid Id, string Text, bool Done);
internal sealed record TodoState(TodoEntry[] Items)
{
    internal static TodoState Empty { get; } = new([]);
}

/// <summary>One atomic local list per persistent host widget instance, shared by both faces.</summary>
internal sealed class TodoStore
{
    internal const int MaxTasks = 80;
    internal const int MaxTextLength = 120;

    private static readonly ConcurrentDictionary<string, TodoStore> Stores = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile TodoState? _state;
    internal string FilePath { get; }

    private TodoStore(string filePath) => FilePath = filePath;

    internal static TodoStore ForInstance(string directory, string instanceId)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(instanceId))).ToLowerInvariant();
        var path = Path.Combine(Path.GetFullPath(directory), "todo", key + ".json");
        return Stores.GetOrAdd(path, static p => new(p));
    }

    internal async Task<TodoState> ReadAsync()
    {
        if (_state is { } loaded) return loaded;
        await _gate.WaitAsync().ConfigureAwait(false);
        try { return await ReadLockedAsync().ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    internal Task<TodoState> AddAsync(string title)
    {
        var text = Clean(title);
        return ChangeAsync(state =>
        {
            if (text.Length == 0 || state.Items.Length >= MaxTasks) return state;
            return new([.. state.Items, new TodoEntry(Guid.NewGuid(), text, false)]);
        });
    }

    internal Task<TodoState> SetDoneAsync(Guid id, bool done) => ChangeAsync(state =>
    {
        var index = Array.FindIndex(state.Items, item => item.Id == id);
        if (index < 0 || state.Items[index].Done == done) return state;
        var items = (TodoEntry[])state.Items.Clone();
        items[index] = items[index] with { Done = done };
        return new(items);
    });

    internal Task<TodoState> RemoveAsync(Guid id) => ChangeAsync(state =>
    {
        if (!state.Items.Any(x => x.Id == id)) return state;
        return new(state.Items.Where(x => x.Id != id).ToArray());
    });

    private async Task<TodoState> ChangeAsync(Func<TodoState, TodoState> update)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var before = await ReadLockedAsync().ConfigureAwait(false);
            var after = update(before);
            if (!ReferenceEquals(before, after))
            {
                await AtomicJsonFile.WriteAsync(FilePath, after).ConfigureAwait(false);
                _state = after;
            }
            return after;
        }
        finally { _gate.Release(); }
    }

    private async Task<TodoState> ReadLockedAsync()
    {
        if (_state is { } loaded) return loaded;
        var raw = await AtomicJsonFile.ReadAsync<TodoState>(FilePath).ConfigureAwait(false);
        var items = (raw?.Items ?? []).OfType<TodoEntry>().Where(item => item.Id != Guid.Empty)
            .Select(item => item with { Text = Clean(item.Text) })
            .Where(item => item.Text.Length > 0)
            .DistinctBy(item => item.Id).Take(MaxTasks).ToArray();
        return _state = items.Length == 0 ? TodoState.Empty : new(items);
    }

    internal static string Clean(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        var flat = string.Join(' ', input.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (flat.Length <= MaxTextLength) return flat;
        var end = char.IsHighSurrogate(flat[MaxTextLength - 1]) ? MaxTextLength - 1 : MaxTextLength;
        return flat[..end].TrimEnd();
    }
}