using System.Text.Json;
using ComicTraffic.Api.Domain.Entities;
using ComicTraffic.Api.Infrastructure.Persistence;
using ComicTraffic.Api.Infrastructure.Services;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ComicTraffic.Api.Application.Features.Media;

public class MediaItemDto
{
    public Guid Id { get; set; }
    public string ExternalId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string MediaType { get; set; } = "Movie";
    public int ReleaseYear { get; set; }
    public string Overview { get; set; } = string.Empty;
    public string PosterUrl { get; set; } = string.Empty;
    public string BackdropUrl { get; set; } = string.Empty;
    public List<string> Genres { get; set; } = new();
    public string PublisherOrStudio { get; set; } = string.Empty;
    public string CreatorOrDirector { get; set; } = string.Empty;
    public string RuntimeOrIssueCount { get; set; } = string.Empty;
    public string AgeRating { get; set; } = string.Empty;
    public CumulativeRatingSummary CumulativeRating { get; set; } = new();
}

public record GetMediaCatalogQuery(
    string? MediaType = null,
    string? SearchTerm = null,
    string? Genre = null,
    double? MinCumulativeScore = null,
    string? SortBy = "cumulative_desc"
) : IRequest<List<MediaItemDto>>;

public record GetMediaDetailByExternalIdQuery(
    string ExternalId,
    Dictionary<string, double>? CustomWeights = null
) : IRequest<MediaItemDto?>;

public record CalculateCustomCumulativeCommand(
    string ExternalId,
    Dictionary<string, double> CustomWeights,
    List<ExternalRatingSource>? AdHocSources = null
) : IRequest<CumulativeRatingSummary>;

public class MediaComparisonResultDto
{
    public List<MediaItemDto> Items { get; set; } = new();
    public string HighestCumulativeWinnerId { get; set; } = string.Empty;
    public string HighestCriticWinnerId { get; set; } = string.Empty;
    public string HighestAudienceWinnerId { get; set; } = string.Empty;
    public string MostPolarizingItemId { get; set; } = string.Empty;
    public Dictionary<string, string> PerSourceWinners { get; set; } = new();
}

public record CompareMediaItemsQuery(List<string> ExternalIds) : IRequest<MediaComparisonResultDto>;

public sealed record LiveSearchResponseDto(
    List<MediaItemDto> Items,
    Dictionary<string, LiveMediaSearchService.ProviderDiagnostic> Providers,
    bool Fallback);

public record SearchLiveExternalApisCommand(string Query) : IRequest<LiveSearchResponseDto>;

public record FetchTmdbCuratedRowCommand(string Category, string? MediaType = null) : IRequest<List<MediaItemDto>>;

public class SearchLiveExternalApisCommandHandler : IRequestHandler<SearchLiveExternalApisCommand, LiveSearchResponseDto>
{
    private readonly ComicTrafficDbContext _db;
    private readonly ICumulativeRatingCalculator _calculator;
    private readonly LiveMediaSearchService _liveSearch;

    public SearchLiveExternalApisCommandHandler(
        ComicTrafficDbContext db,
        ICumulativeRatingCalculator calculator,
        LiveMediaSearchService liveSearch)
    {
        _db = db;
        _calculator = calculator;
        _liveSearch = liveSearch;
    }

    public async Task<LiveSearchResponseDto> Handle(SearchLiveExternalApisCommand request, CancellationToken cancellationToken)
    {
        string cleanQuery = (request.Query ?? string.Empty).Trim();
        if (cleanQuery.Length < 2)
        {
            return new LiveSearchResponseDto(
                new List<MediaItemDto>(),
                new Dictionary<string, LiveMediaSearchService.ProviderDiagnostic>(),
                false);
        }

        // 1. Live external APIs first (real provider scores only, zero synthesized scores).
        var live = await _liveSearch.SearchAsync(cleanQuery, cancellationToken);
        if (live.Items.Count > 0)
        {
            await MediaMapper.ApplyPersistedCommunityRatingsAsync(_db, _calculator, live.Items, cancellationToken);
            return new LiveSearchResponseDto(live.Items, live.Providers, false);
        }

        // 2. Seeded database is strictly a fallback when all live providers return zero hits or are unreachable.
        string lowerQuery = cleanQuery.ToLowerInvariant();
        string[] queryTokens = lowerQuery
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length >= 2)
            .ToArray();

        var fallbackItems = new List<MediaItemDto>();
        try
        {
            var dbMatches = await _db.MediaItems.AsNoTracking()
                .Where(m => m.Title.ToLower().Contains(lowerQuery) ||
                            m.Overview.ToLower().Contains(lowerQuery) ||
                            m.CreatorOrDirector.ToLower().Contains(lowerQuery) ||
                            m.PublisherOrStudio.ToLower().Contains(lowerQuery) ||
                            m.GenresCsv.ToLower().Contains(lowerQuery))
                .Take(40)
                .ToListAsync(cancellationToken);

            fallbackItems = dbMatches
                .Select(m => MediaMapper.ToDto(m, _calculator))
                .OrderByDescending(item => ComputeFallbackRank(item, lowerQuery, queryTokens))
                .ThenByDescending(item => item.CumulativeRating.FinalCumulativeAverage)
                .ToList();
        }
        catch
        {
            // Fallback lookup is best effort
        }

        return new LiveSearchResponseDto(fallbackItems, live.Providers, fallbackItems.Count > 0);
    }

    private static int ComputeFallbackRank(MediaItemDto item, string lowerQuery, string[] queryTokens)
    {
        string title = (item.Title ?? string.Empty).ToLowerInvariant();
        if (title == lowerQuery) return 1000;
        if (title.StartsWith(lowerQuery, StringComparison.Ordinal)) return 700;
        if (title.Contains(lowerQuery, StringComparison.Ordinal)) return 450;

        int score = 0;
        string meta = $"{item.CreatorOrDirector} {item.PublisherOrStudio} {string.Join(' ', item.Genres)}".ToLowerInvariant();
        foreach (string tok in queryTokens)
        {
            if (title.Contains(tok, StringComparison.Ordinal)) score += 120;
            else if (meta.Contains(tok, StringComparison.Ordinal)) score += 60;
        }
        return score;
    }
}

public class FetchTmdbCuratedRowCommandHandler : IRequestHandler<FetchTmdbCuratedRowCommand, List<MediaItemDto>>
{
    private readonly ComicTrafficDbContext _db;
    private readonly ICumulativeRatingCalculator _calculator;
    private readonly IConfiguration _config;
    private readonly LiveMediaSearchService _liveSearch;

    public FetchTmdbCuratedRowCommandHandler(
        ComicTrafficDbContext db,
        ICumulativeRatingCalculator calculator,
        IConfiguration config,
        LiveMediaSearchService liveSearch)
    {
        _db = db;
        _calculator = calculator;
        _config = config;
        _liveSearch = liveSearch;
    }

    public async Task<List<MediaItemDto>> Handle(FetchTmdbCuratedRowCommand request, CancellationToken cancellationToken)
    {
        try
        {
            var list = await _liveSearch.FetchTmdbCuratedAsync(
                request.Category ?? "trending",
                request.MediaType,
                cancellationToken);
            if (list.Count > 0)
                return list;
        }
        catch
        {
            // Fall back to database catalog
        }

        var dbQuery = _db.MediaItems.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(request.MediaType) &&
            Enum.TryParse<MediaCategory>(request.MediaType, true, out var cat))
        {
            dbQuery = dbQuery.Where(m => m.MediaType == cat);
        }
        var dbItems = await dbQuery.OrderByDescending(m => m.FinalCumulativeAverage).ToListAsync(cancellationToken);
        return dbItems.Select(m => MediaMapper.ToDto(m, _calculator)).ToList();
    }
}

public class GetMediaCatalogQueryHandler : IRequestHandler<GetMediaCatalogQuery, List<MediaItemDto>>
{
    private readonly ComicTrafficDbContext _db;
    private readonly ICumulativeRatingCalculator _calculator;

    public GetMediaCatalogQueryHandler(ComicTrafficDbContext db, ICumulativeRatingCalculator calculator)
    {
        _db = db;
        _calculator = calculator;
    }

    public async Task<List<MediaItemDto>> Handle(GetMediaCatalogQuery request, CancellationToken cancellationToken)
    {
        var query = _db.MediaItems.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(request.MediaType) &&
            !request.MediaType.Equals("All", StringComparison.OrdinalIgnoreCase) &&
            Enum.TryParse<MediaCategory>(request.MediaType, true, out var parsedCategory))
        {
            query = query.Where(m => m.MediaType == parsedCategory);
        }

        if (request.MinCumulativeScore.HasValue)
        {
            query = query.Where(m => m.FinalCumulativeAverage >= request.MinCumulativeScore.Value);
        }

        var items = await query.ToListAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(request.SearchTerm))
        {
            string term = request.SearchTerm.Trim().ToLowerInvariant();
            items = items.Where(m =>
                m.Title.ToLowerInvariant().Contains(term) ||
                m.PublisherOrStudio.ToLowerInvariant().Contains(term) ||
                m.CreatorOrDirector.ToLowerInvariant().Contains(term) ||
                m.GenresCsv.ToLowerInvariant().Contains(term) ||
                m.Overview.ToLowerInvariant().Contains(term)).ToList();
        }

        if (!string.IsNullOrWhiteSpace(request.Genre) &&
            !request.Genre.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            string g = request.Genre.Trim().ToLowerInvariant();
            items = items.Where(m => m.GenresCsv.ToLowerInvariant().Contains(g)).ToList();
        }

        items = (request.SortBy?.ToLowerInvariant()) switch
        {
            "year_desc" => items.OrderByDescending(m => m.ReleaseYear).ThenByDescending(m => m.FinalCumulativeAverage).ToList(),
            "votes_desc" => items.OrderByDescending(m => m.TotalVoteCount).ToList(),
            "polarizing_desc" => items.OrderByDescending(m => m.PolarizationIndex).ToList(),
            "critic_desc" => items.OrderByDescending(m => m.CriticConsensusScore).ToList(),
            "audience_desc" => items.OrderByDescending(m => m.AudienceConsensusScore).ToList(),
            _ => items.OrderByDescending(m => m.FinalCumulativeAverage).ThenByDescending(m => m.TotalVoteCount).ToList()
        };

        var dtos = items.Select(m => MediaMapper.ToDto(m, _calculator)).ToList();
        await MediaMapper.ApplyPersistedCommunityRatingsAsync(_db, _calculator, dtos, cancellationToken);
        return dtos;
    }
}

public class GetMediaDetailByExternalIdQueryHandler : IRequestHandler<GetMediaDetailByExternalIdQuery, MediaItemDto?>
{
    private readonly ComicTrafficDbContext _db;
    private readonly ICumulativeRatingCalculator _calculator;

    public GetMediaDetailByExternalIdQueryHandler(ComicTrafficDbContext db, ICumulativeRatingCalculator calculator)
    {
        _db = db;
        _calculator = calculator;
    }

    public async Task<MediaItemDto?> Handle(GetMediaDetailByExternalIdQuery request, CancellationToken cancellationToken)
    {
        var item = await _db.MediaItems.AsNoTracking()
            .FirstOrDefaultAsync(m => m.ExternalId == request.ExternalId, cancellationToken);

        if (item == null) return null;
        var dto = MediaMapper.ToDto(item, _calculator, request.CustomWeights);
        await MediaMapper.ApplyPersistedCommunityRatingsAsync(_db, _calculator, new[] { dto }, cancellationToken, request.CustomWeights);
        return dto;
    }
}

public class CalculateCustomCumulativeCommandHandler : IRequestHandler<CalculateCustomCumulativeCommand, CumulativeRatingSummary>
{
    private readonly ComicTrafficDbContext _db;
    private readonly ICumulativeRatingCalculator _calculator;

    public CalculateCustomCumulativeCommandHandler(ComicTrafficDbContext db, ICumulativeRatingCalculator calculator)
    {
        _db = db;
        _calculator = calculator;
    }

    public async Task<CumulativeRatingSummary> Handle(CalculateCustomCumulativeCommand request, CancellationToken cancellationToken)
    {
        List<ExternalRatingSource> sources = request.AdHocSources ?? new();

        if (sources.Count == 0 && !string.IsNullOrWhiteSpace(request.ExternalId))
        {
            var item = await _db.MediaItems.AsNoTracking()
                .FirstOrDefaultAsync(m => m.ExternalId == request.ExternalId, cancellationToken);

            if (item != null)
            {
                sources = MediaMapper.DeserializeSources(item.ExternalRatingsJson);
            }
        }

        return _calculator.CalculateCumulativeRating(sources, request.CustomWeights);
    }
}

public class CompareMediaItemsQueryHandler : IRequestHandler<CompareMediaItemsQuery, MediaComparisonResultDto>
{
    private readonly ComicTrafficDbContext _db;
    private readonly ICumulativeRatingCalculator _calculator;

    public CompareMediaItemsQueryHandler(ComicTrafficDbContext db, ICumulativeRatingCalculator calculator)
    {
        _db = db;
        _calculator = calculator;
    }

    public async Task<MediaComparisonResultDto> Handle(CompareMediaItemsQuery request, CancellationToken cancellationToken)
    {
        var ids = (request.ExternalIds ?? new List<string>()).Distinct().ToList();
        var entities = await _db.MediaItems.AsNoTracking()
            .Where(m => ids.Contains(m.ExternalId))
            .ToListAsync(cancellationToken);

        var dtos = entities.Select(m => MediaMapper.ToDto(m, _calculator)).ToList();
        await MediaMapper.ApplyPersistedCommunityRatingsAsync(_db, _calculator, dtos, cancellationToken);
        var result = new MediaComparisonResultDto { Items = dtos };

        if (dtos.Count == 0)
            return result;

        result.HighestCumulativeWinnerId = dtos.OrderByDescending(d => d.CumulativeRating.FinalCumulativeAverage).First().ExternalId;
        result.HighestCriticWinnerId = dtos.OrderByDescending(d => d.CumulativeRating.CriticConsensusScore).First().ExternalId;
        result.HighestAudienceWinnerId = dtos.OrderByDescending(d => d.CumulativeRating.AudienceConsensusScore).First().ExternalId;
        result.MostPolarizingItemId = dtos.OrderByDescending(d => d.CumulativeRating.PolarizationIndex).First().ExternalId;

        var allSourceIds = dtos.SelectMany(d => d.CumulativeRating.Sources.Select(s => s.SourceId)).Distinct();
        foreach (var srcId in allSourceIds)
        {
            var bestForSource = dtos
                .Select(d => new
                {
                    d.ExternalId,
                    Score = d.CumulativeRating.Sources.FirstOrDefault(s => s.SourceId == srcId)?.NormalizedScore ?? -1
                })
                .Where(x => x.Score >= 0)
                .OrderByDescending(x => x.Score)
                .FirstOrDefault();

            if (bestForSource != null)
                result.PerSourceWinners[srcId] = bestForSource.ExternalId;
        }

        return result;
    }
}

internal static class MediaMapper
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static List<ExternalRatingSource> DeserializeSources(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<ExternalRatingSource>>(json, JsonOptions) ?? new();
        }
        catch
        {
            return new();
        }
    }

    public static MediaItemDto ToDto(
        MediaItem entity,
        ICumulativeRatingCalculator calculator,
        IDictionary<string, double>? customWeights = null)
    {
        var sources = DeserializeSources(entity.ExternalRatingsJson);
        var summary = calculator.CalculateCumulativeRating(sources, customWeights);

        return new MediaItemDto
        {
            Id = entity.Id,
            ExternalId = entity.ExternalId,
            Title = entity.Title,
            MediaType = entity.MediaType.ToString(),
            ReleaseYear = entity.ReleaseYear,
            Overview = entity.Overview,
            PosterUrl = entity.PosterUrl,
            BackdropUrl = entity.BackdropUrl,
            Genres = (entity.GenresCsv ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList(),
            PublisherOrStudio = entity.PublisherOrStudio,
            CreatorOrDirector = entity.CreatorOrDirector,
            RuntimeOrIssueCount = entity.RuntimeOrIssueCount,
            AgeRating = entity.AgeRating,
            CumulativeRating = summary
        };
    }

    /// <summary>
    /// Overlays persisted user review ratings from the database onto any list of MediaItemDtos
    /// (catalog or live-searched) so user-submitted ratings survive reloads and appear consistently.
    /// </summary>
    public static async Task ApplyPersistedCommunityRatingsAsync(
        ComicTrafficDbContext db,
        ICumulativeRatingCalculator calculator,
        IReadOnlyList<MediaItemDto> items,
        CancellationToken cancellationToken,
        IDictionary<string, double>? customWeights = null)
    {
        if (items.Count == 0) return;

        List<UserReview> persistedReviews;
        try
        {
            persistedReviews = await db.Reviews.AsNoTracking().ToListAsync(cancellationToken);
        }
        catch
        {
            return;
        }

        if (persistedReviews.Count == 0) return;

        var byExternalId = new Dictionary<string, List<UserReview>>(StringComparer.OrdinalIgnoreCase);
        var byCanonical = new Dictionary<string, List<UserReview>>(StringComparer.OrdinalIgnoreCase);

        foreach (var rev in persistedReviews)
        {
            if (!string.IsNullOrWhiteSpace(rev.ExternalMediaId))
            {
                if (!byExternalId.TryGetValue(rev.ExternalMediaId, out var idList))
                    byExternalId[rev.ExternalMediaId] = idList = new List<UserReview>();
                idList.Add(rev);
            }

            string tk = LiveMediaSearchService.TitleKey(rev.MediaTitle);
            if (!string.IsNullOrEmpty(tk))
            {
                string cKey = $"{tk}|{rev.MediaType}";
                if (!byCanonical.TryGetValue(cKey, out var canonList))
                    byCanonical[cKey] = canonList = new List<UserReview>();
                canonList.Add(rev);
            }
        }

        foreach (var dto in items)
        {
            var matched = new Dictionary<Guid, UserReview>();
            if (byExternalId.TryGetValue(dto.ExternalId, out var direct))
            {
                foreach (var r in direct) matched[r.Id] = r;
            }
            string dtoTitleKey = LiveMediaSearchService.TitleKey(dto.Title);
            if (!string.IsNullOrEmpty(dtoTitleKey) &&
                byCanonical.TryGetValue($"{dtoTitleKey}|{dto.MediaType}", out var canon))
            {
                foreach (var r in canon) matched[r.Id] = r;
            }

            if (matched.Count == 0) continue;

            double avg = Math.Round(matched.Values.Average(r => r.Score), 1);
            var sources = (dto.CumulativeRating?.Sources ?? new List<ExternalRatingSource>())
                .Where(s => !string.Equals(s.SourceId, "comictraffic_community", StringComparison.OrdinalIgnoreCase))
                .ToList();

            sources.Add(new ExternalRatingSource
            {
                SourceId = "comictraffic_community",
                SourceName = "ComicTraffic Community",
                Category = "ComicCommunity",
                RawScoreDisplay = $"{Math.Round(avg / 10.0, 1):0.0} / 10",
                NormalizedScore = avg,
                VoteCount = matched.Count,
                DefaultWeight = 1.15,
                AccentColor = "#a855f7"
            });

            dto.CumulativeRating = calculator.CalculateCumulativeRating(sources, customWeights);
        }
    }
}
