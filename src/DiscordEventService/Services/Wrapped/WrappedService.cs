using System.Collections.Concurrent;
using System.Diagnostics;
using DiscordEventService.Dtos;

namespace DiscordEventService.Services.Wrapped;

public interface IWrappedService
{
    // Null = the bot knows no guild yet. The access is the viewer's own and travels with the index.
    Task<WrappedIndexDto?> GetIndexAsync(WrappedAccessDto access, CancellationToken cancellationToken);

    // Null = not a period ("2026", "all") this guild has.
    Task<WrappedServerDto?> GetServerAsync(string period, CancellationToken cancellationToken);

    // Null = not a period, or nobody a story could be about.
    Task<WrappedPersonalDto?> GetPersonalAsync(string period, ulong userId, CancellationToken cancellationToken);
}

// Wrapped is computed in memory from one load of the guild's history (WrappedDataset). The load
// is kept for a few minutes and shared by every request; the stories of a period are computed on
// first use and kept with it. Nothing is stored: a new load is a new truth, so the January 1st
// "final" numbers need no job, only a request after midnight.
internal sealed class WrappedService(IServiceScopeFactory scopes, ILogger<WrappedService> logger) : IWrappedService, IDisposable
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile Snapshot? _snapshot;

    public async Task<WrappedIndexDto?> GetIndexAsync(WrappedAccessDto access, CancellationToken cancellationToken)
    {
        if (await SnapshotAsync(cancellationToken) is not { } snapshot)
            return null;

        var data = snapshot.Data;
        var byYear = data.Messages.GroupBy(m => m.Local.Year).ToDictionary(g => g.Key, g => g.ToList());
        var years = Enumerable.Range(data.FirstYear, data.LastYear - data.FirstYear + 1)
            .Select(year => new WrappedYearDto(
                year,
                byYear.GetValueOrDefault(year)?.Count ?? 0,
                byYear.GetValueOrDefault(year)?.Select(m => m.AuthorId).Distinct().Count() ?? 0,
                WrappedPeriod.ForYear(year, data.LoadedAtUtc).IsComplete))
            .ToList();

        // In January the year that has just ended is still the story; later the running one is.
        var now = WrappedPeriod.ToLocal(data.LoadedAtUtc);
        var preferred = now.Month == 1 && byYear.ContainsKey(now.Year - 1) ? now.Year - 1 : now.Year;
        var fallback = years.LastOrDefault(y => y.Messages > 0)?.Year ?? preferred;
        return new WrappedIndexDto(
            new WrappedGuildDto(data.GuildId, data.GuildName, data.GuildIconHash),
            years,
            (byYear.ContainsKey(preferred) ? preferred : fallback).ToString(System.Globalization.CultureInfo.InvariantCulture),
            data.LoadedAtUtc,
            access);
    }

    public async Task<WrappedServerDto?> GetServerAsync(string period, CancellationToken cancellationToken) =>
        (await StoryAsync(period, cancellationToken))?.Server;

    public async Task<WrappedPersonalDto?> GetPersonalAsync(string period, ulong userId, CancellationToken cancellationToken) =>
        (await StoryAsync(period, cancellationToken))?.Personal(userId);

    public void Dispose() => _gate.Dispose();

    private async Task<WrappedStory?> StoryAsync(string period, CancellationToken cancellationToken)
    {
        if (await SnapshotAsync(cancellationToken) is not { } snapshot)
            return null;

        var data = snapshot.Data;
        if (WrappedPeriod.Parse(period, data.FirstYear, data.LoadedAtUtc) is not { } parsed)
            return null;

        return snapshot.Stories.GetOrAdd(parsed.Key, _ => new Lazy<WrappedStory>(() => new WrappedStory(data, parsed, logger))).Value;
    }

    private async Task<Snapshot?> SnapshotAsync(CancellationToken cancellationToken)
    {
        if (_snapshot is { } current && IsFresh(current))
            return current;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_snapshot is { } loaded && IsFresh(loaded))
                return loaded;

            await using var scope = scopes.CreateAsyncScope();
            var loader = scope.ServiceProvider.GetRequiredService<WrappedDatasetLoader>();
            var started = Stopwatch.GetTimestamp();
            var data = await loader.LoadAsync(DateTime.UtcNow, cancellationToken);
            if (data is null)
                return null;

            logger.LogInformation(
                "Wrapped dataset loaded in {ElapsedMs} ms: {Messages} messages, {Reactions} reactions, {Voice} voice intervals, {Activities} activity sessions",
                (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds, data.Messages.Count, data.Reactions.Count, data.Voice.Count, data.Activities.Count);
            return _snapshot = new Snapshot(data);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static bool IsFresh(Snapshot snapshot) => DateTime.UtcNow - snapshot.Data.LoadedAtUtc < Lifetime;

    private sealed class Snapshot(WrappedDataset data)
    {
        public WrappedDataset Data { get; } = data;
        public ConcurrentDictionary<string, Lazy<WrappedStory>> Stories { get; } = new();
    }
}
