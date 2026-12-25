using System.Text.Json;
using DiscordEventService.Configuration;
using DiscordEventService.Data;
using DiscordEventService.Data.Entities.Core;
using DiscordEventService.Jobs;
using DiscordEventService.Services.MemeIndexing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Xunit;

namespace DiscordEventService.Tests;

public sealed class MemeSearchServiceTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const ulong GuildDiscordId = 1UL;
    private const ulong ChannelDiscordId = 2UL;
    private const string SearchLogWrites = "wojtus.meme.search_log.writes";
    private const string DefaultModel = "google/gemini-3-flash-preview";
    private const ulong CutoutAttachmentId = 161UL;
    private const ulong ControlAttachmentId = 162UL;

    private DiscordDbContext _db = null!;
    private GuildEntity _guild = null!;
    private ChannelEntity _channel = null!;
    private UserEntity _author = null!;

    public async Task InitializeAsync()
    {
        _db = NewContext();
        await _db.Database.MigrateAsync();

        await _db.MemeSearchLog.ExecuteDeleteAsync();
        await _db.MemeAnnotations.ExecuteDeleteAsync();
        await _db.MemeIndex.ExecuteDeleteAsync();
        await _db.Messages.ExecuteDeleteAsync();
        await _db.Channels.ExecuteDeleteAsync();
        await _db.Users.ExecuteDeleteAsync();
        await _db.Guilds.ExecuteDeleteAsync();

        _guild = new GuildEntity { DiscordId = GuildDiscordId, Name = "g" };
        _db.Guilds.Add(_guild);
        await _db.SaveChangesAsync();

        _channel = new ChannelEntity { DiscordId = ChannelDiscordId, GuildId = _guild.Id, Name = "memes", Type = ChannelType.Text };
        _author = new UserEntity { DiscordId = 3UL, Username = "u" };
        _db.Channels.Add(_channel);
        _db.Users.Add(_author);
        await _db.SaveChangesAsync();
    }

    public Task DisposeAsync() => _db.DisposeAsync().AsTask();

    [Fact]
    public async Task SearchAsync_MultiWordAccentlessQuery_RanksMatchingRowOnly()
    {
        await SeedIndexedMemeAsync(11UL, 1001UL,
            descriptionPl: "Pies siedzi przy komputerze",
            ocrText: "kiedy kod działa za pierwszym razem",
            tags: ["pies", "programowanie"]);
        await SeedIndexedMemeAsync(12UL, 1002UL,
            descriptionPl: "Kot patrzy na lodówkę",
            ocrText: "",
            tags: ["kot"]);

        var hits = await RunSearchAsync("kod dziala");

        var hit = Assert.Single(hits);
        Assert.Equal(11UL, hit.AttachmentDiscordId);
        Assert.Equal(["pies", "programowanie"], hit.Tags);
    }

    // The phase label is shared with every search another test class runs at the same time,
    // so this asserts that each phase was timed, not how often (#401).
    [Fact]
    public async Task SearchAsync_TimesEachPhase()
    {
        await SeedIndexedMemeAsync(13UL, 1003UL, descriptionPl: "Pies", ocrText: "", tags: ["pies"]);
        using var metrics = new MetricsCapture();

        await RunSearchAsync("pies");

        foreach (var phase in new[] { "tokenize", "sql", "map" })
            Assert.NotEmpty(metrics.Of("wojtus.meme.search.phase.duration", "phase", phase));
        Assert.All(metrics.Of("wojtus.meme.search.phase.duration"), m => Assert.True(m.Value >= 0));
    }

    [Fact]
    public async Task SearchAsync_TagHit_OutranksDescriptionOnlyHit()
    {
        await SeedIndexedMemeAsync(21UL, 1101UL,
            descriptionPl: "Mem o czymś zupełnie innym",
            ocrText: "",
            tags: ["rakieta"]);
        await SeedIndexedMemeAsync(22UL, 1102UL,
            descriptionPl: "Start rakieta kończy się klapą",
            ocrText: "",
            tags: ["porażka"]);

        var hits = await RunSearchAsync("rakieta");

        Assert.Equal(2, hits.Count);
        // setweight A (tags) ≫ C (descriptions) under ts_rank.
        Assert.Equal(21UL, hits[0].AttachmentDiscordId);
        Assert.Equal(22UL, hits[1].AttachmentDiscordId);
    }

    [Fact]
    public async Task SearchAsync_PolishInflectedQuery_MatchesViaTrigram()
    {
        await SeedIndexedMemeAsync(31UL, 1201UL,
            descriptionPl: "Mem o bazie danych",
            ocrText: "",
            tags: ["postgres"]);

        // FTS can't stem Polish ("postgresie" ≠ "postgres" in the simple
        // config) — word_similarity is what rescues the inflected query.
        var hits = await RunSearchAsync("postgresie");

        var hit = Assert.Single(hits);
        Assert.Equal(31UL, hit.AttachmentDiscordId);
    }

    // word_similarity("postgresowych", "postgres") is 0.57: above the search threshold of 0.4,
    // below the pg_trgm default of 0.6 that the <% filter falls back to when the search does not
    // set its own (#401).
    [Fact]
    public async Task SearchAsync_TrigramMatchBelowThePgTrgmDefault_IsStillFound()
    {
        await SeedIndexedMemeAsync(32UL, 1202UL,
            descriptionPl: "Mem o bazie danych",
            ocrText: "",
            tags: ["postgres"]);

        var hits = await RunSearchAsync("postgresowych");

        var hit = Assert.Single(hits);
        Assert.Equal(32UL, hit.AttachmentDiscordId);
        Assert.InRange(hit.TrigramSimilarity, 0.4, 0.6);
    }

    // The search changes planner settings for its own transaction. The connection goes back to the
    // pool, so a setting that outlives the search would change the plans of unrelated queries.
    [Fact]
    public async Task SearchAsync_PlannerSettings_DoNotOutliveTheSearch()
    {
        await SeedIndexedMemeAsync(33UL, 1203UL, descriptionPl: "Pies", ocrText: "", tags: ["pies"]);
        await using var db = NewContext();
        await db.Database.OpenConnectionAsync();
        var before = await ReadPlannerSettingsAsync(db);
        var log = MemeSearchTestServices.NewLogWriter(fixture.ConnectionString);

        var hits = await new MemeSearchService(db, log)
            .SearchAsync(GuildDiscordId, "pies", MemeSearchService.DefaultLimit, MemeSearchTestServices.AnyCaller, CancellationToken.None);
        await log.LastWrite;

        Assert.Single(hits);
        Assert.Equal(before, await ReadPlannerSettingsAsync(db));
    }

    [Fact]
    public async Task SearchAsync_RowOnSoftDeletedMessage_IsExcluded()
    {
        await SeedIndexedMemeAsync(41UL, 1301UL,
            descriptionPl: "Unikatowy żółw na deskorolce",
            ocrText: "",
            tags: ["żółw"]);
        await SeedIndexedMemeAsync(42UL, 1302UL,
            descriptionPl: "Unikatowy żółw na hulajnodze",
            ocrText: "",
            tags: ["żółw"],
            messageDeleted: true);

        var hits = await RunSearchAsync("zolw");

        var hit = Assert.Single(hits);
        Assert.Equal(41UL, hit.AttachmentDiscordId);
    }

    // The status row is the gate: an annotation can sit under a row that is not Indexed
    // (an import, or a status row that never reached Indexed). Search must not show it.
    [Theory]
    [InlineData(MemeIndexStatus.Pending)]
    [InlineData(MemeIndexStatus.Failed)]
    [InlineData(MemeIndexStatus.Skipped)]
    public async Task SearchAsync_AnnotationUnderNonIndexedStatusRow_IsNotFound(MemeIndexStatus status)
    {
        var meme = await SeedMemeAsync(51UL, 1401UL, status: status);
        await AddAnnotationAsync(meme,
            descriptionPl: "Niepowtarzalny borsuk gra na perkusji",
            ocrText: "",
            tags: ["borsuk"]);

        var hits = await RunSearchAsync("borsuk");

        Assert.Empty(hits);
    }

    [Fact]
    public async Task SearchAsync_IndexedStatusRowWithoutAnnotation_IsNotFound()
    {
        await SeedMemeAsync(52UL, 1402UL);
        await SeedIndexedMemeAsync(53UL, 1403UL,
            descriptionPl: "Niepowtarzalny borsuk gra na perkusji",
            ocrText: "",
            tags: ["borsuk"]);

        var hits = await RunSearchAsync("borsuk");

        var hit = Assert.Single(hits);
        Assert.Equal(53UL, hit.AttachmentDiscordId);
    }

    [Fact]
    public async Task SearchAsync_OtherGuildRows_AreExcluded()
    {
        await SeedIndexedMemeAsync(61UL, 1501UL,
            descriptionPl: "Jednorożec w innym lochu",
            ocrText: "",
            tags: ["jednorożec"],
            guildDiscordId: 999UL);

        var hits = await RunSearchAsync("jednorozec");

        Assert.Empty(hits);
    }

    [Fact]
    public async Task SearchAsync_EqualScores_BreakTiesByMessageRecency()
    {
        // Repost dedupe copies annotations verbatim → identical scores.
        await SeedIndexedMemeAsync(71UL, 1601UL,
            descriptionPl: "Słoń maluje płot",
            ocrText: "",
            tags: ["słoń"],
            messageCreatedAtUtc: DateTime.UtcNow.AddDays(-30));
        await SeedIndexedMemeAsync(72UL, 1602UL,
            descriptionPl: "Słoń maluje płot",
            ocrText: "",
            tags: ["słoń"],
            messageCreatedAtUtc: DateTime.UtcNow.AddDays(-1));

        var hits = await RunSearchAsync("slon");

        Assert.Equal(2, hits.Count);
        Assert.Equal(72UL, hits[0].AttachmentDiscordId);
    }

    [Fact]
    public async Task SearchAsync_MoreHitsThanLimit_ReturnsOnlyLimit()
    {
        await SeedIndexedMemeAsync(81UL, 1701UL, "Trzy wielbłądy na pustyni", "", ["wielbłąd"]);
        await SeedIndexedMemeAsync(82UL, 1702UL, "Dwa wielbłądy w oazie", "", ["wielbłąd"]);
        await SeedIndexedMemeAsync(83UL, 1703UL, "Jeden wielbłąd w biurze", "", ["wielbłąd"]);

        var hits = await RunSearchAsync("wielblad", limit: 2);

        Assert.Equal(2, hits.Count);
    }

    [Fact]
    public async Task SearchAsync_TwoAnnotationsOfOneMeme_ReturnsItOnceRankedByBestAnnotation()
    {
        // The weak annotation goes in first and is the newer one: a query that picks a row by
        // insert order or by indexed_at_utc instead of by score takes the wrong one.
        var meme = await SeedMemeAsync(111UL, 2001UL);
        await AddAnnotationAsync(meme,
            descriptionPl: "Start rakieta kończy się klapą",
            ocrText: "",
            tags: ["porażka"],
            modelId: "model/weak",
            indexedAtUtc: DateTime.UtcNow);
        await AddAnnotationAsync(meme,
            descriptionPl: "Mem o czymś zupełnie innym",
            ocrText: "",
            tags: ["rakieta"],
            modelId: "model/best",
            indexedAtUtc: DateTime.UtcNow.AddDays(-7));
        // Control: one annotation with exactly the best annotation's content.
        await SeedIndexedMemeAsync(112UL, 2002UL,
            descriptionPl: "Mem o czymś zupełnie innym",
            ocrText: "",
            tags: ["rakieta"],
            messageCreatedAtUtc: DateTime.UtcNow.AddDays(-1));
        await SeedIndexedMemeAsync(113UL, 2003UL,
            descriptionPl: "Statek kosmiczny na wyrzutni",
            ocrText: "rakieta",
            tags: ["kosmos"]);

        var hits = await RunSearchAsync("rakieta");

        // Tag hit (A) for 111 and its control, then the OCR hit (B). The tie goes to the newer message.
        Assert.Equal([111UL, 112UL, 113UL], hits.Select(h => h.AttachmentDiscordId));
        Assert.Equal(hits[1].Score, hits[0].Score, precision: 10);
        Assert.Equal(["rakieta"], hits[0].Tags);
        Assert.Equal("Mem o czymś zupełnie innym", hits[0].DescriptionPl);
    }

    [Fact]
    public async Task SearchAsync_QueryMatchedByOnlyOneAnnotation_StillFindsMeme()
    {
        var meme = await SeedMemeAsync(121UL, 2101UL);
        await AddAnnotationAsync(meme,
            descriptionPl: "Zwierzak śpi na kanapie",
            ocrText: "",
            tags: ["kot"],
            modelId: "model/a");
        await AddAnnotationAsync(meme,
            descriptionPl: "Skoczek narciarski w locie",
            ocrText: "",
            tags: ["małysz"],
            modelId: "model/b");

        var forSecondModel = await RunSearchAsync("malysz");
        var forFirstModel = await RunSearchAsync("kot");
        var forNeither = await RunSearchAsync("wielblad");

        Assert.Equal(121UL, Assert.Single(forSecondModel).AttachmentDiscordId);
        Assert.Equal(121UL, Assert.Single(forFirstModel).AttachmentDiscordId);
        Assert.Empty(forNeither);
    }

    [Fact]
    public async Task SearchAsync_MoreMatchingAnnotationsThanLimit_LimitCountsAttachments()
    {
        // All three annotations of 133 outscore the other two memes, so a LIMIT taken over
        // annotation rows would fill both slots with 133. The best meme has the HIGHEST attachment
        // id on purpose: a LIMIT inside the per-attachment subquery (ordered by attachment id)
        // would return 131 and 132 and lose it.
        await SeedIndexedMemeAsync(131UL, 2201UL, "Wielbłąd pije wodę w oazie", "", ["oaza"]);
        await SeedIndexedMemeAsync(132UL, 2202UL, "Wielbłąd siedzi w biurze", "", ["biuro"]);
        var meme = await SeedMemeAsync(133UL, 2203UL);
        await AddAnnotationAsync(meme, "Zwierzę na pustyni", "", ["wielbłąd"], modelId: "model/a");
        await AddAnnotationAsync(meme, "Garbate zwierzę", "", ["wielbłąd", "pustynia"], modelId: "model/b");
        await AddAnnotationAsync(meme, "Karawana o zachodzie", "", ["wielbłąd", "karawana"], modelId: "model/c");

        var hits = await RunSearchAsync("wielblad", limit: 2);

        Assert.Equal(2, hits.Count);
        Assert.Equal(2, hits.Select(h => h.AttachmentDiscordId).Distinct().Count());
        Assert.Equal(133UL, hits[0].AttachmentDiscordId);
    }

    // Weight A (#368): a hit in a field people search by outranks the same words in the OCR
    // text (B) and in a description (C).
    [Theory]
    [InlineData("templates", "paski tvp", "paski")]
    [InlineData("search_phrases", "kiedy deploy w piątek", "piatek")]
    [InlineData("people", "Adam Małysz", "malysz")]
    [InlineData("franchise", "Wiedźmin", "wiedzmin")]
    [InlineData("source", "kwejk", "kwejk")]
    public async Task SearchAsync_HitInASchemaV2Field_OutranksOcrOnlyAndDescriptionOnlyHits(string field, string value, string query)
    {
        // The field hit sits on the oldest message. Equal scores go to the newest one, so a field
        // that lost its weight cannot pass on the tie-break.
        await SeedIndexedMemeAsync(141UL, 2301UL, "Mem o czymś zupełnie innym", "", ["inne"],
            messageCreatedAtUtc: DateTime.UtcNow.AddDays(-30), configure: a => SetField(a, field, value));
        await SeedIndexedMemeAsync(142UL, 2302UL, "Napis na obrazku", ocrText: value, ["napis"],
            messageCreatedAtUtc: DateTime.UtcNow.AddDays(-20));
        await SeedIndexedMemeAsync(143UL, 2303UL, $"Obrazek: {value}", "", ["obrazek"],
            messageCreatedAtUtc: DateTime.UtcNow.AddDays(-10));

        var hits = await RunSearchAsync(query);

        Assert.Equal([141UL, 142UL, 143UL], hits.Select(h => h.AttachmentDiscordId));
        Assert.True(hits[0].Score > hits[1].Score, $"field hit {hits[0].Score} must beat the OCR hit {hits[1].Score}");
        Assert.True(hits[1].Score > hits[2].Score, $"OCR hit {hits[1].Score} must beat the description hit {hits[2].Score}");
    }

    // "other" is the bucket for a platform outside the list, not a word someone searches for.
    [Fact]
    public async Task SearchAsync_SourceOther_IsNotASearchWord()
    {
        await SeedIndexedMemeAsync(151UL, 2401UL, "Kot śpi na kanapie", "", ["kot"], configure: a => a.Source = MemeSources.Other);

        var byBucket = await RunSearchAsync("other");
        var byTag = await RunSearchAsync("kot");

        Assert.Empty(byBucket);
        Assert.Equal(151UL, Assert.Single(byTag).AttachmentDiscordId);
    }

    // Stored by the real writer, not seeded: the cut-out rule and the search columns have to meet.
    [Fact]
    public async Task SearchAsync_CutoutStoredThroughTheWriter_IsNotFoundByTheDroppedName()
    {
        await IndexCutoutAndItsControlThroughTheWriterAsync();

        var byFullName = await RunSearchAsync(FakeMemeHttpHandler.PersonName);
        var bySurname = await RunSearchAsync("kowalski");

        // Only the control: the same model output on an image kind the rule does not cover.
        Assert.Equal([ControlAttachmentId], byFullName.Select(h => h.AttachmentDiscordId));
        Assert.Equal([ControlAttachmentId], bySurname.Select(h => h.AttachmentDiscordId));
    }

    [Fact]
    public async Task SearchAsync_CutoutStoredThroughTheWriter_IsStillFoundByItsRemainingTags()
    {
        await IndexCutoutAndItsControlThroughTheWriterAsync();

        var hits = await RunSearchAsync("emotka");

        var cutout = Assert.Single(hits, h => h.AttachmentDiscordId == CutoutAttachmentId);
        Assert.Equal(FakeMemeHttpHandler.NameFreeTags, cutout.Tags);
    }

    // #380: search_phrases are natural language at weight A, so "w" and "na" used to score like
    // content words. The function-word row sits on the newest message: a tie goes to it.
    [Fact]
    public async Task SearchAsync_FunctionWordOnlyMatch_DoesNotOutrankContentMatch()
    {
        await SeedIndexedMemeAsync(171UL, 2601UL, "Zwierzak pozuje do zdjęcia", "", ["pies"],
            messageCreatedAtUtc: DateTime.UtcNow.AddDays(-30));
        await SeedIndexedMemeAsync(172UL, 2602UL, "Zwierzak pozuje do zdjęcia", "", ["kot"],
            messageCreatedAtUtc: DateTime.UtcNow.AddDays(-1),
            configure: a => a.SearchPhrases = ["kot w butach na plaży", "w domu na kanapie"]);

        var hits = await RunSearchAsync("pies w kapeluszu na rowerze");

        Assert.Equal([171UL, 172UL], hits.Select(h => h.AttachmentDiscordId));
        Assert.True(hits[0].Score > hits[1].Score, $"content hit {hits[0].Score} must beat the function-word hit {hits[1].Score}");
    }

    // #380: the stop list must stay out of the filter. In the 'simple' config an inflected query
    // ("steamie" for "steam") has no lexeme match, and the function word is what lets the row through.
    [Fact]
    public async Task SearchAsync_RowReachableOnlyThroughAFunctionWord_IsStillReturned()
    {
        await SeedIndexedMemeAsync(181UL, 2701UL, "Kot siedzi na parapecie", "", ["kot"]);

        var hits = await RunSearchAsync("psy na rowerach");

        Assert.Equal(181UL, Assert.Single(hits).AttachmentDiscordId);
    }

    // #380: a query of function words only keeps them in the rank query, so field weights still
    // order the hits. The weight-A hit sits on the older message: with no rank the tie goes to 192.
    [Fact]
    public async Task SearchAsync_QueryOfFunctionWordsOnly_StillRanksByFieldWeight()
    {
        await SeedIndexedMemeAsync(191UL, 2801UL, "Mem o czymś zupełnie innym", "", ["inne"],
            messageCreatedAtUtc: DateTime.UtcNow.AddDays(-30),
            configure: a => a.SearchPhrases = ["w lesie"]);
        await SeedIndexedMemeAsync(192UL, 2802UL, "Spacer w lesie", "", ["inne"],
            messageCreatedAtUtc: DateTime.UtcNow.AddDays(-1));

        var hits = await RunSearchAsync("w");

        Assert.Equal([191UL, 192UL], hits.Select(h => h.AttachmentDiscordId));
        Assert.True(hits[0].Score > hits[1].Score, $"weight-A hit {hits[0].Score} must beat the description hit {hits[1].Score}");
    }

    [Fact]
    public async Task SearchAsync_NoMatch_ReturnsEmpty()
    {
        await SeedIndexedMemeAsync(91UL, 1801UL, "Pies siedzi przy komputerze", "", ["pies"]);

        var hits = await RunSearchAsync("kwantowa termodynamika frytek");

        Assert.Empty(hits);
    }

    [Fact]
    public async Task SearchAsync_QueryWithoutWordCharacters_ReturnsEmptyWithoutQuerying()
    {
        await SeedIndexedMemeAsync(101UL, 1901UL, "Cokolwiek", "", ["cokolwiek"]);

        var hits = await RunSearchAsync("!!! ??? ((( |||");

        Assert.Empty(hits);
    }

    // ───────────────────────────── Search log (#384) ─────────────────────────────

    [Fact]
    public async Task SearchAsync_WithHits_LogsOneRowWithTheRankedHitsAndTheirScoreParts()
    {
        // 211 has two annotations: the log must name the one that won. 212 is an OCR hit (weight B).
        var meme = await SeedMemeAsync(211UL, 2901UL);
        await AddAnnotationAsync(meme, "Start rakieta kończy się klapą", "", ["porażka"], modelId: "model/weak");
        await AddAnnotationAsync(meme, "Mem o czymś zupełnie innym", "", ["rakieta"], modelId: "model/best");
        await SeedIndexedMemeAsync(212UL, 2902UL, "Statek kosmiczny na wyrzutni", ocrText: "rakieta", ["kosmos"]);
        var caller = new MemeSearchCaller(MemeSearchSource.SlashCommand, ChannelDiscordId: 77UL, UserDiscordId: 42UL);

        var hits = await RunSearchAsync("Rakieta W Kosmosie!", limit: 3, caller);

        Assert.Equal([211UL, 212UL], hits.Select(h => h.AttachmentDiscordId));

        var row = Assert.Single(await ReadSearchLogAsync());
        Assert.Equal(GuildDiscordId, row.GuildDiscordId);
        Assert.Equal(77UL, row.ChannelDiscordId);
        Assert.Equal(42UL, row.UserDiscordId);
        Assert.Equal(MemeSearchSource.SlashCommand, row.Source);
        Assert.Equal("Rakieta W Kosmosie!", row.Query);
        Assert.Equal(["rakieta", "w", "kosmosie"], row.Tokens);
        Assert.Equal(["rakieta", "kosmosie"], row.RankTokens);
        Assert.Equal(3, row.ResultLimit);
        Assert.Equal(2, row.ResultCount);
        Assert.False(row.ZeroResults);
        Assert.True(row.DurationMs > 0, $"duration {row.DurationMs} ms");
        Assert.InRange(row.SearchedAtUtc, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow);
        Assert.Equal(0.5, row.TrigramWeight);
        Assert.Equal(0.4, row.TrigramThreshold);
        Assert.Equal(MemeSearchService.RankStopListVersion, row.StopListVersion);

        Assert.Equal([1, 2], row.Results.Select(r => r.Rank));
        Assert.Equal(hits.Select(h => h.AttachmentDiscordId), row.Results.Select(r => r.AttachmentDiscordId));
        Assert.Equal(hits.Select(h => h.Score), row.Results.Select(r => r.Score));
        Assert.Equal("model/best", row.Results[0].ModelId);
        Assert.Equal(DefaultModel, row.Results[1].ModelId);
        Assert.All(row.Results, r =>
        {
            Assert.Equal(OpenRouterClient.PromptVersion, r.PromptVersion);
            Assert.True(r.TsRank > 0, $"ts_rank {r.TsRank}");
            Assert.True(r.TrigramSimilarity > 0, $"trigram {r.TrigramSimilarity}");
            // The two parts are the score: nothing else is in it.
            Assert.Equal(r.TsRank + row.TrigramWeight * r.TrigramSimilarity, r.Score, precision: 6);
        });
        // Weight A (tag) against weight B (OCR), same trigram match.
        Assert.True(row.Results[0].TsRank > row.Results[1].TsRank);
    }

    [Fact]
    public async Task SearchAsync_NoMatch_LogsAZeroResultRow()
    {
        await SeedIndexedMemeAsync(221UL, 3001UL, "Pies siedzi przy komputerze", "", ["pies"]);

        var hits = await RunSearchAsync("kwantowa termodynamika frytek");

        Assert.Empty(hits);
        var row = Assert.Single(await ReadSearchLogAsync());
        Assert.Equal("kwantowa termodynamika frytek", row.Query);
        Assert.Equal(["kwantowa", "termodynamika", "frytek"], row.Tokens);
        Assert.Equal(0, row.ResultCount);
        Assert.True(row.ZeroResults);
        Assert.Empty(row.Results);
    }

    // No SQL runs for such a query, and the person still gets "nothing found": it is a search.
    [Fact]
    public async Task SearchAsync_QueryWithoutWordCharacters_LogsAZeroResultRowWithNoTokens()
    {
        var hits = await RunSearchAsync("!!! ???");

        Assert.Empty(hits);
        var row = Assert.Single(await ReadSearchLogAsync());
        Assert.Equal("!!! ???", row.Query);
        Assert.Empty(row.Tokens);
        Assert.Empty(row.RankTokens);
        Assert.True(row.ZeroResults);
    }

    [Fact]
    public async Task SearchAsync_LogWriteFails_StillReturnsTheHitsAndWarnsOnce()
    {
        await SeedIndexedMemeAsync(231UL, 3101UL, "Mem o bazie danych", "", ["postgres"]);
        // Nothing listens on port 1: the log write cannot connect. The search has its own connection.
        var deadDatabase = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Port = 1, Timeout = 2 }.ConnectionString;
        var logger = new RecordingLogger();
        var log = MemeSearchTestServices.NewLogWriter(deadDatabase, logger.For<MemeSearchLogWriter>());
        using var metrics = new MetricsCapture();

        await using var db = NewContext();
        var caller = new MemeSearchCaller(MemeSearchSource.SlashCommand, ChannelDiscordId: 77UL, UserDiscordId: 424242UL);
        var hits = await new MemeSearchService(db, log)
            .SearchAsync(GuildDiscordId, "postgres", MemeSearchService.DefaultLimit, caller, CancellationToken.None);
        await log.LastWrite;

        Assert.Equal(231UL, Assert.Single(hits).AttachmentDiscordId);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal("Meme search log row lost: source SlashCommand, 1 hits", entry.Message);
        // What a person typed, and who, stay out of the application log.
        Assert.DoesNotContain("postgres", entry.Message);
        Assert.DoesNotContain("424242", entry.Message);
        Assert.Empty(await ReadSearchLogAsync());
        // The lost row is counted. The counter has no label a test can own: at least this one.
        Assert.NotEmpty(metrics.Of(SearchLogWrites, "outcome", "failed"));
    }

    // Other classes write rows in parallel: at least one "written" for the one row of this test.
    [Fact]
    public async Task SearchAsync_LogRowWritten_CountsAWrittenRow()
    {
        using var metrics = new MetricsCapture();

        await RunSearchAsync("cokolwiek");

        Assert.Single(await ReadSearchLogAsync());
        Assert.NotEmpty(metrics.Of(SearchLogWrites, "outcome", "written"));
    }

    [Fact]
    public async Task SearchPageAsync_ConsecutivePages_ContinueWithNoOverlapNoGapAndOneTotal()
    {
        await SeedPagingCorpusAsync();

        List<MemeSearchPage> pages = [];
        for (var offset = 0; offset < 9; offset += 3)
            pages.Add(await RunSearchPageAsync("zyrafa", offset, limit: 3));

        // 7 attachments, 8 annotations: the total counts attachments, and is the same on every page.
        Assert.All(pages, p => Assert.Equal(7, p.Total));
        // Newest message first. 303 and 304 share a message and a score: only the attachment id
        // orders them, and the page break falls between them.
        Assert.Equal([301UL, 302UL, 303UL], pages[0].Hits.Select(h => h.AttachmentDiscordId));
        Assert.Equal([304UL, 305UL, 306UL], pages[1].Hits.Select(h => h.AttachmentDiscordId));
        Assert.Equal([307UL], pages[2].Hits.Select(h => h.AttachmentDiscordId));
        Assert.Equal(pages[0].Hits[2].Score, pages[1].Hits[0].Score);
        Assert.Equal(pages[0].Hits[2].MessageCreatedAtUtc, pages[1].Hits[0].MessageCreatedAtUtc);
    }

    [Fact]
    public async Task SearchPageAsync_OffsetPastTheEnd_ReturnsNoHitsAndTotalZero()
    {
        await SeedPagingCorpusAsync();

        var page = await RunSearchPageAsync("zyrafa", offset: 50, limit: 3);

        Assert.Empty(page.Hits);
        Assert.Equal(0, page.Total);
    }

    [Fact]
    public async Task SearchAsync_FirstPage_LogsOffsetZero()
    {
        await SeedPagingCorpusAsync();

        await RunSearchAsync("zyrafa", limit: 3);

        var row = Assert.Single(await ReadSearchLogAsync());
        Assert.Equal(0, row.ResultOffset);
        Assert.Equal([1, 2, 3], row.Results.Select(r => r.Rank));
    }

    [Fact]
    public async Task SearchPageAsync_PageTurn_LogsItsOffsetAndAbsoluteRanks()
    {
        await SeedPagingCorpusAsync();
        var caller = new MemeSearchCaller(MemeSearchSource.PageButton, ChannelDiscordId: 77UL, UserDiscordId: 42UL);

        var page = await RunSearchPageAsync("zyrafa", offset: 3, limit: 3, caller);

        var row = Assert.Single(await ReadSearchLogAsync());
        Assert.Equal(MemeSearchSource.PageButton, row.Source);
        Assert.Equal(77UL, row.ChannelDiscordId);
        Assert.Equal(42UL, row.UserDiscordId);
        Assert.Equal(3, row.ResultOffset);
        Assert.Equal(3, row.ResultLimit);
        Assert.Equal(3, row.ResultCount);
        Assert.Equal([4, 5, 6], row.Results.Select(r => r.Rank));
        Assert.Equal(page.Hits.Select(h => h.AttachmentDiscordId), row.Results.Select(r => r.AttachmentDiscordId));
    }

    // 7 attachments with the same annotation text, so every score is equal and only the message
    // time and the attachment id order them. 303 and 304 are two attachments of one message: a
    // real tie on score and time. 305 has a second annotation: one meme, two matching rows.
    private async Task SeedPagingCorpusAsync()
    {
        var now = DateTime.UtcNow;
        foreach (var (attachmentId, daysAgo) in new[] { (301UL, 1), (302UL, 2), (304UL, 3), (305UL, 4), (306UL, 5), (307UL, 6) })
        {
            var meme = await SeedIndexedMemeAsync(
                attachmentId, 4000UL + attachmentId, "Żyrafa je liście", "", ["żyrafa"],
                messageCreatedAtUtc: now.AddDays(-daysAgo));

            if (attachmentId == 304UL)
                await SeedSecondAttachmentAsync(meme, 303UL, "Żyrafa je liście", ["żyrafa"]);
            if (attachmentId == 305UL)
                await AddAnnotationAsync(meme, "Żyrafa je liście", "", ["żyrafa"], modelId: "model/second");
        }
    }

    private async Task SeedSecondAttachmentAsync(MemeIndexEntity first, ulong attachmentDiscordId, string descriptionPl, string[] tags)
    {
        var meme = new MemeIndexEntity
        {
            MessageId = first.MessageId,
            GuildDiscordId = first.GuildDiscordId,
            ChannelDiscordId = first.ChannelDiscordId,
            MessageDiscordId = first.MessageDiscordId,
            AttachmentDiscordId = attachmentDiscordId,
            FileName = $"meme-{attachmentDiscordId}.png",
            FileSizeBytes = 1234,
            ContentType = "image/png",
            ContentHash = $"hash-{attachmentDiscordId}",
            Status = MemeIndexStatus.Indexed
        };
        _db.MemeIndex.Add(meme);
        await _db.SaveChangesAsync();
        await AddAnnotationAsync(meme, descriptionPl, "", tags);
    }

    private async Task<MemeSearchPage> RunSearchPageAsync(
        string query, int offset, int limit, MemeSearchCaller? caller = null)
    {
        await using var db = NewContext();
        var log = MemeSearchTestServices.NewLogWriter(fixture.ConnectionString);
        var page = await new MemeSearchService(db, log)
            .SearchPageAsync(GuildDiscordId, query, offset, limit, caller ?? MemeSearchTestServices.AnyCaller, CancellationToken.None);
        await log.LastWrite;
        return page;
    }

    // Raw SQL: session settings are not in the EF model.
    private static Task<string> ReadPlannerSettingsAsync(DiscordDbContext db) =>
        db.Database.SqlQuery<string>($"""
            SELECT concat_ws(',', current_setting('enable_seqscan'), current_setting('cpu_operator_cost'),
                             current_setting('max_parallel_workers_per_gather'), current_setting('min_parallel_table_scan_size'),
                             current_setting('parallel_setup_cost'), current_setting('jit')) AS "Value"
            """).SingleAsync();

    private async Task<List<MemeSearchLogEntity>> ReadSearchLogAsync()
    {
        await using var db = NewContext();
        return await db.MemeSearchLog
            .Include(s => s.Results.OrderBy(r => r.Rank))
            .AsNoTracking()
            .ToListAsync();
    }

    private async Task<List<MemeSearchHit>> RunSearchAsync(
        string query, int limit = MemeSearchService.DefaultLimit, MemeSearchCaller? caller = null)
    {
        await using var db = NewContext();
        var log = MemeSearchTestServices.NewLogWriter(fixture.ConnectionString);
        var hits = await new MemeSearchService(db, log)
            .SearchAsync(GuildDiscordId, query, limit, caller ?? MemeSearchTestServices.AnyCaller, CancellationToken.None);
        await log.LastWrite;
        return hits;
    }

    // One meme with one annotation — the shape every single-writer test needs.
    private async Task<MemeIndexEntity> SeedIndexedMemeAsync(
        ulong attachmentDiscordId,
        ulong messageDiscordId,
        string descriptionPl,
        string ocrText,
        string[] tags,
        bool messageDeleted = false,
        ulong guildDiscordId = GuildDiscordId,
        DateTime? messageCreatedAtUtc = null,
        Action<MemeAnnotationEntity>? configure = null)
    {
        var meme = await SeedMemeAsync(
            attachmentDiscordId, messageDiscordId, MemeIndexStatus.Indexed, messageDeleted, guildDiscordId, messageCreatedAtUtc);
        await AddAnnotationAsync(meme, descriptionPl, ocrText, tags, configure: configure);
        return meme;
    }

    private async Task<MemeIndexEntity> SeedMemeAsync(
        ulong attachmentDiscordId,
        ulong messageDiscordId,
        MemeIndexStatus status = MemeIndexStatus.Indexed,
        bool messageDeleted = false,
        ulong guildDiscordId = GuildDiscordId,
        DateTime? messageCreatedAtUtc = null)
    {
        var message = new MessageEntity
        {
            DiscordId = messageDiscordId,
            ChannelId = _channel.Id,
            GuildId = _guild.Id,
            AuthorId = _author.Id,
            HasAttachments = true,
            CreatedAtUtc = messageCreatedAtUtc ?? DateTime.UtcNow,
            IsDeleted = messageDeleted,
            DeletedAtUtc = messageDeleted ? DateTime.UtcNow : null
        };
        _db.Messages.Add(message);
        await _db.SaveChangesAsync();

        var meme = new MemeIndexEntity
        {
            MessageId = message.Id,
            GuildDiscordId = guildDiscordId,
            ChannelDiscordId = ChannelDiscordId,
            MessageDiscordId = messageDiscordId,
            AttachmentDiscordId = attachmentDiscordId,
            FileName = $"meme-{attachmentDiscordId}.png",
            FileSizeBytes = 1234,
            ContentType = "image/png",
            ContentHash = $"hash-{attachmentDiscordId}",
            Status = status,
            Error = status is MemeIndexStatus.Failed or MemeIndexStatus.Skipped ? "seeded by test" : null
        };
        _db.MemeIndex.Add(meme);
        await _db.SaveChangesAsync();
        return meme;
    }

    private async Task AddAnnotationAsync(
        MemeIndexEntity meme,
        string descriptionPl,
        string ocrText,
        string[] tags,
        string modelId = DefaultModel,
        DateTime? indexedAtUtc = null,
        Action<MemeAnnotationEntity>? configure = null)
    {
        var annotation = new MemeAnnotationEntity
        {
            MemeIndexId = meme.Id,
            AttachmentDiscordId = meme.AttachmentDiscordId,
            ModelId = modelId,
            PromptVersion = OpenRouterClient.PromptVersion,
            IndexedAtUtc = indexedAtUtc ?? DateTime.UtcNow,
            DescriptionPl = descriptionPl,
            DescriptionEn = "english description",
            OcrText = ocrText,
            Tags = tags,
            RawResponseJson = "{}"
        };
        configure?.Invoke(annotation);
        _db.MemeAnnotations.Add(annotation);
        await _db.SaveChangesAsync();
    }

    private static void SetField(MemeAnnotationEntity annotation, string field, string value)
    {
        switch (field)
        {
            case "templates":
                annotation.Templates = [value];
                break;
            case "search_phrases":
                annotation.SearchPhrases = [value];
                break;
            // Both columns, as the writer fills them. Only people_names feeds the search columns.
            case "people":
                annotation.People = JsonSerializer.Serialize(
                    new[] { new MemePerson { Name = value, Evidence = MemePersonEvidence.WidelyRecognized } });
                annotation.PeopleNames = [value];
                break;
            case "franchise":
                annotation.Franchise = value;
                break;
            case "source":
                annotation.Source = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(field), field, "not a schema v2 weight-A field");
        }
    }

    // One message with two images, through the live hook and MemeAttachmentIndexer: a cut-out
    // that names a person, and the same model output on another image kind.
    private async Task IndexCutoutAndItsControlThroughTheWriterAsync()
    {
        const ulong MessageDiscordId = 2501UL;
        byte[] cutoutImage = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 1, 1, 1];
        byte[] controlImage = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 2, 2, 2];
        var http = new FakeMemeHttpHandler();
        http.SetImage(CutoutAttachmentId, cutoutImage);
        http.SetImage(ControlAttachmentId, controlImage);
        http.CutoutFor.Add(cutoutImage);
        http.NamedPersonFor.Add(controlImage);

        // The 4-field PascalCase shape MessageEventHandler/MessagesBackfillJob serialize.
        var attachments = new[] { CutoutAttachmentId, ControlAttachmentId }.Select(id =>
            $"{{\"Id\":{id},\"Url\":\"https://cdn.test/attachments/{ChannelDiscordId}/{id}/meme-{id}.png?ex=expired\",\"FileName\":\"meme-{id}.png\",\"FileSize\":123}}");
        _db.Messages.Add(new MessageEntity
        {
            DiscordId = MessageDiscordId,
            ChannelId = _channel.Id,
            GuildId = _guild.Id,
            AuthorId = _author.Id,
            HasAttachments = true,
            AttachmentsJson = $"[{string.Join(",", attachments)}]",
            CreatedAtUtc = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<DiscordDbContext>(o => o
            .UseNpgsql(fixture.ConnectionString)
            .UseSnakeCaseNamingConvention());
        services.Configure<MemeIndexOptions>(o =>
        {
            o.ChannelIds = [ChannelDiscordId];
            // The live hook does nothing without it (#369).
            o.AutomaticIndexing = true;
        });
        services.Configure<OpenRouterOptions>(o =>
        {
            o.ApiKey = "test-key";
            o.Model = DefaultModel;
            o.RequestDelayMs = 0;
        });
        services.Configure<DiscordOptions>(o => o.Token = new string('x', 60));
        services.AddSingleton<IHttpClientFactory>(new FakeHttpClientFactory(http));
        services.AddScoped<MemeSampleService>();
        services.AddScoped<AttachmentUrlRefreshService>();
        services.AddScoped<OpenRouterClient>();
        services.AddScoped<MemeAttachmentIndexer>();
        services.AddScoped<BackfillJobExecutor>();
        services.AddScoped<MemeIndexingJob>();

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<MemeIndexingJob>()
            .IndexMessageAsync(GuildDiscordId, MessageDiscordId, CancellationToken.None);
    }

    private DiscordDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<DiscordDbContext>()
            .UseNpgsql(fixture.ConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options;
        return new DiscordDbContext(options);
    }
}
