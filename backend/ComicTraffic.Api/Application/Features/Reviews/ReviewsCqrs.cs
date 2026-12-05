using System.Text.Json;
using ComicTraffic.Api.Domain.Entities;
using ComicTraffic.Api.Infrastructure.Persistence;
using ComicTraffic.Api.Infrastructure.Services;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ComicTraffic.Api.Application.Features.Reviews;

public class ReviewResultDto
{
    public UserReview Review { get; set; } = new();
    public double UpdatedCumulativeAverage { get; set; }
    public double UpdatedCommunityScore { get; set; }
    public int UpdatedCommunityVoteCount { get; set; }
    public bool IsUpdate { get; set; }
}

public record GetAllReviewsQuery(int Limit = 200) : IRequest<List<UserReview>>;

public record GetMediaReviewsQuery(string ExternalMediaId) : IRequest<List<UserReview>>;

public record SubmitReviewCommand(
    Guid UserId,
    string Username,
    string ExternalMediaId,
    string MediaTitle,
    string MediaType,
    double Score,
    string Headline,
    string ReviewText,
    bool ContainsSpoilers = false
) : IRequest<ReviewResultDto>;

public record VoteReviewHelpfulCommand(Guid ReviewId) : IRequest<UserReview?>;

public record DeleteReviewCommand(
    Guid ReviewId,
    Guid RequestingUserId,
    string RequestingRole = "User"
) : IRequest<bool>;

public record ReportReviewCommand(
    Guid? ReviewId,
    string ExternalMediaId,
    Guid? ReporterUserId,
    string Reason,
    string Details = ""
) : IRequest<ContentReport>;

public class GetAllReviewsQueryHandler : IRequestHandler<GetAllReviewsQuery, List<UserReview>>
{
    private readonly ComicTrafficDbContext _db;

    public GetAllReviewsQueryHandler(ComicTrafficDbContext db)
    {
        _db = db;
    }

    public async Task<List<UserReview>> Handle(GetAllReviewsQuery request, CancellationToken cancellationToken)
    {
        int take = Math.Clamp(request.Limit, 1, 500);
        return await _db.Reviews.AsNoTracking()
            .OrderByDescending(r => r.CreatedAt)
            .Take(take)
            .ToListAsync(cancellationToken);
    }
}

public class GetMediaReviewsQueryHandler : IRequestHandler<GetMediaReviewsQuery, List<UserReview>>
{
    private readonly ComicTrafficDbContext _db;

    public GetMediaReviewsQueryHandler(ComicTrafficDbContext db)
    {
        _db = db;
    }

    public async Task<List<UserReview>> Handle(GetMediaReviewsQuery request, CancellationToken cancellationToken)
    {
        return await _db.Reviews.AsNoTracking()
            .Where(r => r.ExternalMediaId == request.ExternalMediaId)
            .OrderByDescending(r => r.HelpfulVotes)
            .ThenByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);
    }
}

public class SubmitReviewCommandHandler : IRequestHandler<SubmitReviewCommand, ReviewResultDto>
{
    private readonly ComicTrafficDbContext _db;
    private readonly ICumulativeRatingCalculator _calculator;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public SubmitReviewCommandHandler(ComicTrafficDbContext db, ICumulativeRatingCalculator calculator)
    {
        _db = db;
        _calculator = calculator;
    }

    public async Task<ReviewResultDto> Handle(SubmitReviewCommand request, CancellationToken cancellationToken)
    {
        double normalizedScore = Math.Clamp(request.Score, 0, 100);
        Enum.TryParse<MediaCategory>(request.MediaType, true, out var category);

        string authorHandle = !string.IsNullOrWhiteSpace(request.Username)
            ? request.Username.Trim()
            : $"User_{request.UserId.ToString("N")[..6]}";

        // One published review per user per title (IMDb-style): update the existing one instead of adding a second.
        var review = await _db.Reviews.FirstOrDefaultAsync(
            r => r.UserId == request.UserId && r.ExternalMediaId == request.ExternalMediaId,
            cancellationToken);
        bool isUpdate = review != null;

        if (review == null)
        {
            review = new UserReview
            {
                UserId = request.UserId,
                Username = authorHandle,
                ExternalMediaId = request.ExternalMediaId,
                MediaTitle = request.MediaTitle,
                MediaType = category,
                HelpfulVotes = 1,
                CreatedAt = DateTime.UtcNow
            };
            _db.Reviews.Add(review);
        }

        review.Score = normalizedScore;
        review.Headline = request.Headline.Trim();
        review.ReviewText = request.ReviewText.Trim();
        review.ContainsSpoilers = request.ContainsSpoilers;
        await _db.SaveChangesAsync(cancellationToken);

        // Compute authoritative community score across ALL persisted reviews for this title
        var mediaReviews = await _db.Reviews.AsNoTracking()
            .Where(r => r.ExternalMediaId == request.ExternalMediaId)
            .ToListAsync(cancellationToken);

        int voteCount = Math.Max(1, mediaReviews.Count);
        double updatedCommunity = mediaReviews.Count > 0
            ? Math.Round(mediaReviews.Average(r => r.Score), 1)
            : normalizedScore;
        double updatedCumulative = updatedCommunity;

        var mediaItem = await _db.MediaItems.FirstOrDefaultAsync(
            m => m.ExternalId == request.ExternalMediaId,
            cancellationToken);

        if (mediaItem != null)
        {
            var sources = JsonSerializer.Deserialize<List<ExternalRatingSource>>(mediaItem.ExternalRatingsJson, JsonOptions) ?? new();
            sources.RemoveAll(s => string.Equals(s.SourceId, "comictraffic_community", StringComparison.OrdinalIgnoreCase));
            sources.Add(new ExternalRatingSource
            {
                SourceId = "comictraffic_community",
                SourceName = "ComicTraffic Community",
                Category = "ComicCommunity",
                NormalizedScore = updatedCommunity,
                RawScoreDisplay = $"{Math.Round(updatedCommunity / 10.0, 1):0.0} / 10",
                VoteCount = voteCount,
                DefaultWeight = 1.15,
                AccentColor = "#a855f7"
            });

            var summary = _calculator.CalculateCumulativeRating(sources);
            mediaItem.ExternalRatingsJson = JsonSerializer.Serialize(sources, JsonOptions);
            mediaItem.FinalCumulativeAverage = summary.FinalCumulativeAverage;
            mediaItem.BayesianWeightedScore = summary.BayesianWeightedScore;
            mediaItem.CriticConsensusScore = summary.CriticConsensusScore;
            mediaItem.AudienceConsensusScore = summary.AudienceConsensusScore;
            mediaItem.PolarizationIndex = summary.PolarizationIndex;
            mediaItem.ConsensusTier = summary.ConsensusTier;
            mediaItem.TotalVoteCount = summary.TotalAggregatedVotes;
            mediaItem.LastUpdated = DateTime.UtcNow;

            updatedCumulative = summary.FinalCumulativeAverage;
            await _db.SaveChangesAsync(cancellationToken);
        }

        return new ReviewResultDto
        {
            Review = review,
            UpdatedCumulativeAverage = updatedCumulative,
            UpdatedCommunityScore = updatedCommunity,
            UpdatedCommunityVoteCount = voteCount,
            IsUpdate = isUpdate
        };
    }
}

public class VoteReviewHelpfulCommandHandler : IRequestHandler<VoteReviewHelpfulCommand, UserReview?>
{
    private readonly ComicTrafficDbContext _db;

    public VoteReviewHelpfulCommandHandler(ComicTrafficDbContext db)
    {
        _db = db;
    }

    public async Task<UserReview?> Handle(VoteReviewHelpfulCommand request, CancellationToken cancellationToken)
    {
        var review = await _db.Reviews.FirstOrDefaultAsync(r => r.Id == request.ReviewId, cancellationToken);
        if (review == null)
            return null;

        review.HelpfulVotes += 1;
        await _db.SaveChangesAsync(cancellationToken);
        return review;
    }
}

public class DeleteReviewCommandHandler : IRequestHandler<DeleteReviewCommand, bool>
{
    private readonly ComicTrafficDbContext _db;
    private readonly ICumulativeRatingCalculator _calculator;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public DeleteReviewCommandHandler(ComicTrafficDbContext db, ICumulativeRatingCalculator calculator)
    {
        _db = db;
        _calculator = calculator;
    }

    public async Task<bool> Handle(DeleteReviewCommand request, CancellationToken cancellationToken)
    {
        var review = await _db.Reviews.FirstOrDefaultAsync(r => r.Id == request.ReviewId, cancellationToken);
        if (review == null)
            return false;

        bool isAdmin = string.Equals(request.RequestingRole, "Admin", StringComparison.OrdinalIgnoreCase);
        if (!isAdmin && review.UserId != request.RequestingUserId)
            throw new UnauthorizedAccessException("You can only delete your own reviews.");

        string mediaId = review.ExternalMediaId;
        _db.Reviews.Remove(review);
        await _db.SaveChangesAsync(cancellationToken);

        var mediaItem = await _db.MediaItems.FirstOrDefaultAsync(m => m.ExternalId == mediaId, cancellationToken);
        if (mediaItem != null)
        {
            var remaining = await _db.Reviews.AsNoTracking()
                .Where(r => r.ExternalMediaId == mediaId)
                .ToListAsync(cancellationToken);

            var sources = JsonSerializer.Deserialize<List<ExternalRatingSource>>(mediaItem.ExternalRatingsJson, JsonOptions) ?? new();
            sources.RemoveAll(s => string.Equals(s.SourceId, "comictraffic_community", StringComparison.OrdinalIgnoreCase));

            if (remaining.Count > 0)
            {
                double avg = Math.Round(remaining.Average(r => r.Score), 1);
                sources.Add(new ExternalRatingSource
                {
                    SourceId = "comictraffic_community",
                    SourceName = "ComicTraffic Community",
                    Category = "ComicCommunity",
                    NormalizedScore = avg,
                    RawScoreDisplay = $"{Math.Round(avg / 10.0, 1)} / 10",
                    VoteCount = remaining.Count,
                    DefaultWeight = 1.15,
                    AccentColor = "#a855f7"
                });
            }

            var summary = _calculator.CalculateCumulativeRating(sources);
            mediaItem.ExternalRatingsJson = JsonSerializer.Serialize(sources, JsonOptions);
            mediaItem.FinalCumulativeAverage = summary.FinalCumulativeAverage;
            mediaItem.BayesianWeightedScore = summary.BayesianWeightedScore;
            mediaItem.CriticConsensusScore = summary.CriticConsensusScore;
            mediaItem.AudienceConsensusScore = summary.AudienceConsensusScore;
            mediaItem.PolarizationIndex = summary.PolarizationIndex;
            mediaItem.ConsensusTier = summary.ConsensusTier;
            mediaItem.TotalVoteCount = summary.TotalAggregatedVotes;
            mediaItem.LastUpdated = DateTime.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);
        }

        return true;
    }
}

public class ReportReviewCommandHandler : IRequestHandler<ReportReviewCommand, ContentReport>
{
    private static readonly HashSet<string> AllowedReasons = new(StringComparer.OrdinalIgnoreCase)
    {
        "Spam", "Harassment", "Spoilers", "CopyrightDMCA", "Other"
    };

    private readonly ComicTrafficDbContext _db;

    public ReportReviewCommandHandler(ComicTrafficDbContext db)
    {
        _db = db;
    }

    public async Task<ContentReport> Handle(ReportReviewCommand request, CancellationToken cancellationToken)
    {
        string reason = AllowedReasons.Contains(request.Reason ?? string.Empty)
            ? request.Reason!.Trim()
            : "Other";

        string details = (request.Details ?? string.Empty).Trim();
        if (details.Length > 1000) details = details[..1000];

        var report = new ContentReport
        {
            ReviewId = request.ReviewId,
            ExternalMediaId = (request.ExternalMediaId ?? string.Empty).Trim(),
            ReporterUserId = request.ReporterUserId,
            Reason = reason,
            Details = details,
            Status = "Open",
            CreatedAt = DateTime.UtcNow
        };

        _db.ContentReports.Add(report);
        await _db.SaveChangesAsync(cancellationToken);
        return report;
    }
}
