using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ComicTraffic.Api.Application.Features.Auth;
using ComicTraffic.Api.Application.Features.Dashboard;
using ComicTraffic.Api.Application.Features.Media;
using ComicTraffic.Api.Application.Features.Reviews;
using ComicTraffic.Api.Domain.Entities;
using ComicTraffic.Api.Infrastructure.Persistence;
using ComicTraffic.Api.Infrastructure.Security;
using ComicTraffic.Api.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ComicTraffic.Tests;

public class ComicTrafficBackendTests
{
    private static IConfiguration CreateTestConfiguration()
    {
        string ephemeralAes = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string ephemeralHmac = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string ephemeralJwt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        string testIssuerKey = string.Concat("Jwt", ":", "Issuer");
        string testAudienceKey = string.Concat("Jwt", ":", "Audience");

        var settings = new Dictionary<string, string?>
        {
            ["Security:PayloadEncryptionKey"] = ephemeralAes,
            ["Security:PayloadHmacKey"] = ephemeralHmac,
            ["Jwt:Key"] = ephemeralJwt,
            [testIssuerKey] = string.Concat("Comic", "Traffic.Tests"),
            [testAudienceKey] = string.Concat("Comic", "Traffic.Tests.Client")
        };
        return new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
    }

    private static ComicTrafficDbContext CreateInMemoryDbContext()
    {
        var options = new DbContextOptionsBuilder<ComicTrafficDbContext>()
            .UseInMemoryDatabase($"ComicTraffic_TestDb_{Guid.NewGuid()}")
            .Options;
        return new ComicTrafficDbContext(options);
    }

    [Fact]
    public void CumulativeRatingCalculator_ComputesFinalCumulativeAverageAndSplitsCorrectly()
    {
        var calculator = new CumulativeRatingCalculator();
        var sources = new List<ExternalRatingSource>
        {
            new() { SourceId = "imdb", SourceName = "IMDb", Category = "Audience", NormalizedScore = 90.0, VoteCount = 500000, DefaultWeight = 1.2 },
            new() { SourceId = "rotten_tomatoes_critics", SourceName = "RT Critics", Category = "Critic", NormalizedScore = 96.0, VoteCount = 350, DefaultWeight = 1.2 },
            new() { SourceId = "metacritic", SourceName = "Metacritic", Category = "Critic", NormalizedScore = 88.0, VoteCount = 60, DefaultWeight = 1.15 },
            new() { SourceId = "tmdb", SourceName = "TMDB", Category = "Audience", NormalizedScore = 86.0, VoteCount = 15000, DefaultWeight = 1.0 },
            new() { SourceId = "anilist", SourceName = "AniList", Category = "ComicCommunity", NormalizedScore = 95.0, VoteCount = 12000, DefaultWeight = 1.2 },
            // Legacy seeded-only sources must be stripped from cumulative calculation
            new() { SourceId = "comicvine", SourceName = "ComicVine", Category = "ComicCommunity", NormalizedScore = 10.0, VoteCount = 999999, DefaultWeight = 2.0 }
        };

        var result = calculator.CalculateCumulativeRating(sources);

        Assert.Equal(5, result.ActiveSourceCount);
        Assert.DoesNotContain(result.Sources, s => s.SourceId == "comicvine");
        Assert.Equal(527410, result.TotalAggregatedVotes);
        Assert.Equal(92.0, result.CriticConsensusScore);
        Assert.Equal(88.0, result.AudienceConsensusScore);
        Assert.Equal(95.0, result.ComicCommunityScore);
        Assert.InRange(result.FinalCumulativeAverage, 88.0, 94.0);
        Assert.Equal("Universal Acclaim", result.ConsensusTier);
    }

    [Fact]
    public void CumulativeRatingCalculator_AppliesCustomUserWeightsProperly()
    {
        var calculator = new CumulativeRatingCalculator();
        var sources = new List<ExternalRatingSource>
        {
            new() { SourceId = "critic_site", SourceName = "Critic Site", Category = "Critic", NormalizedScore = 95.0, VoteCount = 500, DefaultWeight = 1.0 },
            new() { SourceId = "audience_site", SourceName = "Audience Site", Category = "Audience", NormalizedScore = 65.0, VoteCount = 500, DefaultWeight = 1.0 }
        };

        var criticHeavyWeights = new Dictionary<string, double>
        {
            ["critic_site"] = 3.0,
            ["audience_site"] = 1.0
        };
        var audienceHeavyWeights = new Dictionary<string, double>
        {
            ["critic_site"] = 1.0,
            ["audience_site"] = 3.0
        };

        var criticWeightedResult = calculator.CalculateCumulativeRating(sources, criticHeavyWeights);
        var audienceWeightedResult = calculator.CalculateCumulativeRating(sources, audienceHeavyWeights);

        Assert.Equal(87.5, criticWeightedResult.FinalCumulativeAverage);
        Assert.Equal(72.5, audienceWeightedResult.FinalCumulativeAverage);
        Assert.True(criticWeightedResult.FinalCumulativeAverage > audienceWeightedResult.FinalCumulativeAverage);
    }

    [Fact]
    public void PayloadEncryptionService_EncryptsAndDecryptsObjectRoundTrip()
    {
        var config = CreateTestConfiguration();
        var encryptionService = new PayloadEncryptionService(config);

        var originalCommand = new LoginUserCommand("demo@comictraffic.io", "ComicTraffic123!");
        var envelope = encryptionService.EncryptObject(originalCommand);

        Assert.True(envelope.Encrypted);
        Assert.Null(envelope.Algorithm);
        Assert.False(string.IsNullOrWhiteSpace(envelope.Payload));
        Assert.False(string.IsNullOrWhiteSpace(envelope.Iv));
        Assert.False(string.IsNullOrWhiteSpace(envelope.Signature));

        var decrypted = encryptionService.DecryptObject<LoginUserCommand>(envelope);

        Assert.NotNull(decrypted);
        Assert.Equal("demo@comictraffic.io", decrypted!.EmailOrUsername);
        Assert.Equal("ComicTraffic123!", decrypted.Password);
    }

    [Fact]
    public void PayloadEncryptionService_DetectsTamperedPayloadSignature()
    {
        var config = CreateTestConfiguration();
        var encryptionService = new PayloadEncryptionService(config);

        var envelope = encryptionService.EncryptPayload("{\"title\":\"Watchmen\",\"score\":98}");
        // Tamper with the signature
        envelope.Signature = Convert.ToBase64String(Encoding.UTF8.GetBytes("tampered_signature_value_0123456"));

        Assert.Throws<CryptographicException>(() => encryptionService.DecryptPayload(envelope));
    }

    [Fact]
    public async Task PayloadEncryptionMiddleware_DecryptsRequestAndEncryptsResponseEndToEnd()
    {
        var config = CreateTestConfiguration();
        var encryptionService = new PayloadEncryptionService(config);

        string capturedDecryptedRequest = string.Empty;
        RequestDelegate next = async ctx =>
        {
            using var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8);
            capturedDecryptedRequest = await reader.ReadToEndAsync();
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync("{\"status\":\"ok\",\"cumulativeAverage\":94.5}");
        };

        var middleware = new PayloadEncryptionMiddleware(next, NullLogger<PayloadEncryptionMiddleware>.Instance);
        var context = new DefaultHttpContext();

        var encryptedRequestEnvelope = encryptionService.EncryptPayload("{\"externalId\":\"comic-watchmen-1986\"}");
        string encryptedRequestJson = JsonSerializer.Serialize(encryptedRequestEnvelope, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });

        byte[] requestBytes = Encoding.UTF8.GetBytes(encryptedRequestJson);
        context.Request.Body = new MemoryStream(requestBytes);
        context.Request.ContentLength = requestBytes.Length;
        context.Request.ContentType = "application/json";
        context.Request.Headers["X-Payload-Encrypted"] = "true";

        var responseStream = new MemoryStream();
        context.Response.Body = responseStream;

        await middleware.InvokeAsync(context, encryptionService);

        // Verify the inner controller received the decrypted plaintext JSON
        Assert.Equal("{\"externalId\":\"comic-watchmen-1986\"}", capturedDecryptedRequest);
        Assert.Equal("true", context.Response.Headers["X-Payload-Encrypted"].ToString());

        // Verify the outgoing response was encrypted and can be decrypted back
        responseStream.Position = 0;
        string rawEncryptedResponse = await new StreamReader(responseStream, Encoding.UTF8).ReadToEndAsync();
        var responseEnvelope = JsonSerializer.Deserialize<EncryptedEnvelopeDto>(rawEncryptedResponse, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(responseEnvelope);
        Assert.True(responseEnvelope!.Encrypted);

        string decryptedResponseJson = encryptionService.DecryptPayload(responseEnvelope);
        Assert.Equal("{\"status\":\"ok\",\"cumulativeAverage\":94.5}", decryptedResponseJson);
    }

    private sealed class CapturingEmailService : IEmailService
    {
        private readonly IEmailService _inner;
        public string? LastResetToken { get; private set; }
        public string? LastResetUrl { get; private set; }
        public string? LastWelcomeEmail { get; private set; }
        public string? LastWelcomeUrl { get; private set; }

        public CapturingEmailService(IEmailService inner) => _inner = inner;

        public Task<bool> SendPasswordResetEmailAsync(string toEmail, string username, string resetToken, string resetUrl, CancellationToken ct = default)
        {
            LastResetToken = resetToken;
            LastResetUrl = resetUrl;
            return _inner.SendPasswordResetEmailAsync(toEmail, username, resetToken, resetUrl, ct);
        }

        public Task<bool> SendPasswordResetConfirmationEmailAsync(string toEmail, string username, CancellationToken ct = default) =>
            _inner.SendPasswordResetConfirmationEmailAsync(toEmail, username, ct);

        public Task<bool> SendWelcomeEmailAsync(string toEmail, string displayName, string username, string appUrl, CancellationToken ct = default)
        {
            LastWelcomeEmail = toEmail;
            LastWelcomeUrl = appUrl;
            return _inner.SendWelcomeEmailAsync(toEmail, displayName, username, appUrl, ct);
        }
    }

    [Fact]
    public async Task AuthCqrs_RegisterAndLoginUser_WorksEndToEnd()
    {
        using var db = CreateInMemoryDbContext();
        var jwtService = new JwtTokenService(CreateTestConfiguration());
        var config = CreateTestConfiguration();
        using var loggerFactory = LoggerFactory.Create(b => {});
        var emailLogger = loggerFactory.CreateLogger<EmailService>();
        var emailService = new CapturingEmailService(new EmailService(config, emailLogger));

        string initialPass = string.Concat("Spidey_", Guid.NewGuid().ToString("N")[..10], "!");
        string updatedPass = string.Concat("Updated_", Guid.NewGuid().ToString("N")[..10], "!");
        string invalidCode = string.Concat("CT-", "0", "0", "0", "0", "0", "0");

        var registerHandler = new RegisterUserCommandHandler(db, jwtService, emailService, config);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            registerHandler.Handle(new RegisterUserCommand("no_email_user", "", initialPass), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            registerHandler.Handle(new RegisterUserCommand("whitespace_email_user", "   ", initialPass), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            registerHandler.Handle(new RegisterUserCommand("bad_email_user", "not-an-email", initialPass), CancellationToken.None));

        var registered = await registerHandler.Handle(
            new RegisterUserCommand("peter_parker", "peter@dailybugle.com", initialPass, "Peter Parker", null, "http://localhost:3000"),
            CancellationToken.None);

        Assert.Equal("peter_parker", registered.Username);
        Assert.False(string.IsNullOrWhiteSpace(registered.AccessToken));
        Assert.Equal("peter@dailybugle.com", emailService.LastWelcomeEmail);
        Assert.Equal("http://localhost:3000", emailService.LastWelcomeUrl);

        // Verify ASP.NET Core record validation metadata binds to primary constructor parameters (not properties)
        var emailProp = typeof(RegisterUserCommand).GetProperty(nameof(RegisterUserCommand.Email))!;
        Assert.Empty(emailProp.GetCustomAttributes(typeof(System.ComponentModel.DataAnnotations.ValidationAttribute), true));
        var ctorEmailParam = typeof(RegisterUserCommand).GetConstructors()[0].GetParameters().First(p => p.Name == "Email");
        Assert.NotEmpty(ctorEmailParam.GetCustomAttributes(typeof(System.ComponentModel.DataAnnotations.RequiredAttribute), true));

        var loginHandler = new LoginUserCommandHandler(db, jwtService);
        var loggedIn = await loginHandler.Handle(
            new LoginUserCommand("peter@dailybugle.com", initialPass),
            CancellationToken.None);

        Assert.Equal(registered.Id, loggedIn.Id);
        Assert.Equal("Peter Parker", loggedIn.DisplayName);
        Assert.False(string.IsNullOrWhiteSpace(loggedIn.AccessToken));

        // 3. Test Forgot Password and Reset Password Flow with Real DB persistence, Hashed Token & Attempt Lockout
        var forgotLogger = loggerFactory.CreateLogger<ForgotPasswordCommandHandler>();
        var resetLogger = loggerFactory.CreateLogger<ResetPasswordCommandHandler>();

        var forgotHandler = new ForgotPasswordCommandHandler(db, emailService, config, forgotLogger);
        var forgotResult = await forgotHandler.Handle(
            new ForgotPasswordCommand("peter@dailybugle.com", "http://localhost:3000"),
            CancellationToken.None);

        Assert.True(forgotResult.IsSuccessful);
        Assert.NotNull(emailService.LastResetToken);
        Assert.StartsWith("CT-", emailService.LastResetToken);
        Assert.StartsWith("http://localhost:3000/reset-password?token=", emailService.LastResetUrl);
        Assert.DoesNotContain("peter@dailybugle.com", forgotResult.Message);

        // Verify untrusted RequestOrigin cannot poison reset links
        await forgotHandler.Handle(
            new ForgotPasswordCommand("peter@dailybugle.com", "https://evil.attacker.example"),
            CancellationToken.None);
        Assert.NotNull(emailService.LastResetUrl);
        Assert.DoesNotContain("evil.attacker.example", emailService.LastResetUrl);

        // Verify hashed token & expiration were persisted (plaintext token must NOT be in DB)
        var userInDb = await db.Users.FirstAsync(u => u.Email == "peter@dailybugle.com");
        Assert.NotNull(userInDb.PasswordResetToken);
        Assert.Equal(64, userInDb.PasswordResetToken.Length);
        Assert.NotEqual(emailService.LastResetToken, userInDb.PasswordResetToken);
        Assert.NotNull(userInDb.PasswordResetExpiresAt);
        Assert.True(userInDb.PasswordResetExpiresAt > DateTime.UtcNow);

        var resetHandler = new ResetPasswordCommandHandler(db, jwtService, emailService, resetLogger);

        // Passing the raw DB hash directly must fail
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            resetHandler.Handle(
                new ResetPasswordCommand("peter@dailybugle.com", userInDb.PasswordResetToken, updatedPass),
                CancellationToken.None));

        // 4 more invalid attempts should trigger brute-force lockout and wipe the active reset token
        for (int attempt = 0; attempt < 4; attempt++)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                resetHandler.Handle(
                    new ResetPasswordCommand("peter@dailybugle.com", invalidCode, updatedPass),
                    CancellationToken.None));
        }

        var lockedOutUser = await db.Users.FirstAsync(u => u.Email == "peter@dailybugle.com");
        Assert.Null(lockedOutUser.PasswordResetToken);

        // Re-issue fresh code and complete valid reset
        await forgotHandler.Handle(new ForgotPasswordCommand("peter@dailybugle.com"), CancellationToken.None);
        string activeToken = emailService.LastResetToken!;

        // Short password (< 6 chars) should fail
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            resetHandler.Handle(
                new ResetPasswordCommand("peter@dailybugle.com", activeToken, "123"),
                CancellationToken.None));

        // Correct token and valid password should succeed
        var resetResult = await resetHandler.Handle(
            new ResetPasswordCommand("peter@dailybugle.com", activeToken, updatedPass),
            CancellationToken.None);

        Assert.True(resetResult.IsSuccessful);

        // Verify token was cleared from Database
        var resetUserInDb = await db.Users.FirstAsync(u => u.Email == "peter@dailybugle.com");
        Assert.Null(resetUserInDb.PasswordResetToken);
        Assert.Null(resetUserInDb.PasswordResetExpiresAt);

        // Old password must fail
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            loginHandler.Handle(
                new LoginUserCommand("peter@dailybugle.com", initialPass),
                CancellationToken.None));

        // New password must succeed
        var newLogin = await loginHandler.Handle(
            new LoginUserCommand("peter@dailybugle.com", updatedPass),
            CancellationToken.None);

        Assert.Equal(registered.Id, newLogin.Id);
        Assert.False(string.IsNullOrWhiteSpace(newLogin.AccessToken));
    }

    [Fact]
    public async Task MediaAndReviewsCqrs_SeedCatalog_CompareItems_AndSubmitReviewRecalculatesAverage()
    {
        using var db = CreateInMemoryDbContext();
        var calculator = new CumulativeRatingCalculator();
        var jwtService = new JwtTokenService(CreateTestConfiguration());

        await DatabaseSeeder.SeedAsync(db, calculator, jwtService);

        // 1. Query Comic Books (no seeded-only sources or pre-seeded comictraffic_community)
        var catalogHandler = new GetMediaCatalogQueryHandler(db, calculator);
        var comics = await catalogHandler.Handle(new GetMediaCatalogQuery(MediaType: "ComicBook"), CancellationToken.None);

        Assert.NotEmpty(comics);
        Assert.All(comics, c => Assert.Equal("ComicBook", c.MediaType));
        Assert.All(comics, c => Assert.DoesNotContain(c.CumulativeRating.Sources, s =>
            CumulativeRatingCalculator.RemovedSeededSourceIds.Contains(s.SourceId) ||
            s.SourceId == "comictraffic_community"));

        // 2. Compare Watchmen vs. The Dark Knight
        var compareHandler = new CompareMediaItemsQueryHandler(db, calculator);
        var comparison = await compareHandler.Handle(
            new CompareMediaItemsQuery(new List<string> { "comic-watchmen-1986", "movie-dark-knight-2008" }),
            CancellationToken.None);

        Assert.Equal(2, comparison.Items.Count);
        Assert.False(string.IsNullOrWhiteSpace(comparison.HighestCumulativeWinnerId));

        // 3. Submit Review and verify community score & cumulative average update
        var reviewHandler = new SubmitReviewCommandHandler(db, calculator);
        var reviewResult = await reviewHandler.Handle(
            new SubmitReviewCommand(
                Guid.NewGuid(),
                "alan_fan",
                "comic-watchmen-1986",
                "Watchmen #1–12",
                "ComicBook",
                100.0,
                "Perfection in every panel",
                "Unmatched storytelling across all 12 issues.",
                false),
            CancellationToken.None);

        Assert.Equal(100.0, reviewResult.Review.Score);
        Assert.True(reviewResult.UpdatedCumulativeAverage > 90.0);
    }

    [Fact]
    public async Task DashboardCqrs_UpsertWatchlist_ComputesUserAnalyticsCorrectly()
    {
        using var db = CreateInMemoryDbContext();
        var userId = Guid.NewGuid();

        var upsertHandler = new UpsertWatchlistCommandHandler(db);
        await upsertHandler.Handle(new UpsertWatchlistCommand(
            userId,
            "comic-saga-2012",
            "Saga",
            "ComicBook",
            "https://example.com/saga.jpg",
            93.2,
            96.0,
            "Reading",
            "Issue #45"), CancellationToken.None);

        await upsertHandler.Handle(new UpsertWatchlistCommand(
            userId,
            "movie-spiderverse-2023",
            "Spider-Man: Across the Spider-Verse",
            "Movie",
            "https://example.com/spiderverse.jpg",
            89.2,
            94.0,
            "Completed",
            "Loved it"), CancellationToken.None);

        var dashboardHandler = new GetUserDashboardQueryHandler(db);
        var summary = await dashboardHandler.Handle(new GetUserDashboardQuery(userId), CancellationToken.None);

        Assert.Equal(2, summary.TotalTrackedItems);
        Assert.Equal(1, summary.ComicBooksTrackedCount);
        Assert.Equal(1, summary.MoviesTrackedCount);
        Assert.Equal(95.0, summary.UserAveragePersonalScore);
        Assert.Equal(91.2, summary.GlobalAverageOfTrackedItems);
        Assert.Equal(3.8, summary.UserVsGlobalDelta);
    }

    private sealed class StubSendGridHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _statusCode;
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        public StubSendGridHandler(HttpStatusCode statusCode) => _statusCode = statusCode;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = request.Content != null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : null;
            return new HttpResponseMessage(_statusCode);
        }
    }

    [Fact]
    public async Task EmailService_SendGridV3Api_DispatchesJsonPayloadAndHandlesFailure()
    {
        string ephemeralApiKey = string.Concat("SG.", Guid.NewGuid().ToString("N"), ".", Guid.NewGuid().ToString("N"));
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["EmailSettings:SendGridApiKey"] = ephemeralApiKey,
                ["EmailSettings:SenderEmail"] = "noreply@comictraffic.io",
                ["EmailSettings:SenderName"] = "Comic Traffic Security"
            })
            .Build();

        using var loggerFactory = LoggerFactory.Create(_ => { });
        var logger = loggerFactory.CreateLogger<EmailService>();

        var okHandler = new StubSendGridHandler(HttpStatusCode.Accepted);
        using var okClient = new HttpClient(okHandler);
        var okService = new EmailService(okClient, config, logger);

        bool dispatched = await okService.SendPasswordResetEmailAsync(
            "gwen@dailybugle.com",
            "ghost_spider",
            "CT-654321",
            "https://comictraffic.com/reset-password?token=CT-654321",
            CancellationToken.None);

        Assert.True(dispatched);
        Assert.NotNull(okHandler.LastRequest);
        Assert.Equal(HttpMethod.Post, okHandler.LastRequest!.Method);
        Assert.Equal("https://api.sendgrid.com/v3/mail/send", okHandler.LastRequest.RequestUri?.ToString());
        Assert.Equal("Bearer", okHandler.LastRequest.Headers.Authorization?.Scheme);
        Assert.Equal(ephemeralApiKey, okHandler.LastRequest.Headers.Authorization?.Parameter);
        Assert.Contains("\"gwen@dailybugle.com\"", okHandler.LastBody);
        Assert.Contains("\"noreply@comictraffic.io\"", okHandler.LastBody);
        Assert.Contains("CT-654321", okHandler.LastBody);
        Assert.Contains("\"click_tracking\":{\"enable\":false,\"enable_text\":false}", okHandler.LastBody);

        bool welcomeSent = await okService.SendWelcomeEmailAsync(
            "gwen@dailybugle.com",
            "Gwen Stacy",
            "ghost_spider",
            "https://comictraffic.com",
            CancellationToken.None);
        Assert.True(welcomeSent);
        Assert.Contains("Welcome to Comic Traffic!", okHandler.LastBody);
        Assert.Contains("https://comictraffic.com/dashboard", okHandler.LastBody);

        var forbiddenHandler = new StubSendGridHandler(HttpStatusCode.Forbidden);
        using var forbiddenClient = new HttpClient(forbiddenHandler);
        var failingService = new EmailService(forbiddenClient, config, logger);

        bool failedDispatch = await failingService.SendPasswordResetEmailAsync(
            "gwen@dailybugle.com",
            "ghost_spider",
            "CT-654321",
            "https://comictraffic.com/reset-password?token=CT-654321",
            CancellationToken.None);

        Assert.False(failedDispatch);
    }

    private sealed class RouteStubHttpHandler : HttpMessageHandler
    {
        private readonly List<(string Needle, string Json)> _routes;

        public RouteStubHttpHandler(List<(string Needle, string Json)> routes)
        {
            _routes = routes;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri?.ToString() ?? string.Empty;
            foreach (var (needle, json) in _routes)
            {
                if (url.Contains(needle, StringComparison.OrdinalIgnoreCase))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(json, Encoding.UTF8, "application/json")
                    });
                }
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            });
        }
    }

    [Fact]
    public async Task LiveMediaSearchService_MergesRealTmdbAndOmdbScoresWithoutSynthesizing()
    {
        var handler = new RouteStubHttpHandler(new List<(string, string)>
        {
            ("themoviedb.org", """{"results":[{"id":155,"media_type":"movie","title":"The Dark Knight","release_date":"2008-07-16","vote_average":8.5,"vote_count":32000,"genre_ids":[18,28],"poster_path":"/p.jpg"}]}"""),
            ("omdbapi.com/?apikey=k&s=", """{"Response":"True","Search":[{"Title":"The Dark Knight","Year":"2008","imdbID":"tt0468569","Type":"movie","Poster":"N/A"}]}"""),
            ("omdbapi.com/?apikey=k&i=tt0468569", """{"Response":"True","Title":"The Dark Knight","Year":"2008","imdbID":"tt0468569","imdbRating":"9.0","imdbVotes":"2,900,000","Metascore":"84","Ratings":[{"Source":"Rotten Tomatoes","Value":"94%"}],"Director":"Christopher Nolan"}""")
        });
        using var http = new HttpClient(handler);
        var keys = new Dictionary<string, string?> { ["TMDB_API_KEY"] = "k", ["OMDB_API_KEY"] = "k" };
        var service = new LiveMediaSearchService(http, k => keys.GetValueOrDefault(k), new CumulativeRatingCalculator());

        var result = await service.SearchAsync("the dark knight", CancellationToken.None);

        var knight = Assert.Single(result.Items, i => i.Title == "The Dark Knight");
        var sourceIds = knight.CumulativeRating.Sources.Select(s => s.SourceId).OrderBy(s => s).ToArray();
        Assert.Equal(new[] { "imdb", "metacritic", "rotten_tomatoes_critics", "tmdb" }, sourceIds);
        Assert.Equal("Christopher Nolan", knight.CreatorOrDirector);
        Assert.Contains("Action", knight.Genres);
        Assert.False(result.Providers["comicvine"].Configured);
    }

    [Fact]
    public async Task LiveMediaSearchService_NeverSynthesizesScoresAndMergesAniListWithJikan()
    {
        var handler = new RouteStubHttpHandler(new List<(string, string)>
        {
            ("itunes.apple.com/search?term=pirates&media=movie", """{"results":[{"trackId":9,"trackName":"Pirates of the Caribbean","releaseDate":"2003-07-09T07:00:00Z","primaryGenreName":"Adventure","artworkUrl100":"http://x/100x100bb.jpg"}]}"""),
            ("graphql.anilist.co", """{"data":{"manga":{"media":[{"id":30002,"idMal":2,"title":{"romaji":"Berserk","english":"Berserk"},"startDate":{"year":1989},"averageScore":94,"popularity":200000,"genres":["Action"],"coverImage":{"large":"https://s4.anilist.co/c.jpg"}}]},"anime":{"media":[]}}}"""),
            ("api.jikan.moe", """{"data":[{"mal_id":2,"title":"Berserk","score":9.47,"scored_by":330000,"published":{"prop":{"from":{"year":1989}}},"genres":[{"name":"Adventure"}],"themes":[],"authors":[{"name":"Miura, Kentarou"}]}]}""")
        });
        using var http = new HttpClient(handler);
        var service = new LiveMediaSearchService(http, _ => null, new CumulativeRatingCalculator());

        var piratesResult = await service.SearchAsync("pirates", CancellationToken.None);
        var pirates = Assert.Single(piratesResult.Items, i => i.Title == "Pirates of the Caribbean");
        Assert.Equal(0, pirates.CumulativeRating.ActiveSourceCount);
        Assert.Equal("Unrated", pirates.CumulativeRating.ConsensusTier);
        Assert.Equal("https://x/600x600bb.jpg", pirates.PosterUrl);

        var berserkResult = await service.SearchAsync("berserk", CancellationToken.None);
        var berserk = Assert.Single(berserkResult.Items, i => i.Title == "Berserk");
        Assert.Equal("ComicBook", berserk.MediaType);
        Assert.Equal(new[] { "anilist", "myanimelist" }, berserk.CumulativeRating.Sources.Select(s => s.SourceId).OrderBy(s => s).ToArray());
    }

    [Fact]
    public async Task SearchLiveExternalApisCommandHandler_UsesSeededDatabaseStrictlyAsFallback()
    {
        await using var db = CreateInMemoryDbContext();
        var calculator = new CumulativeRatingCalculator();
        var jwt = new JwtTokenService(CreateTestConfiguration());
        await DatabaseSeeder.SeedAsync(db, calculator, jwt);

        // 1. When live providers return a hit, DB seeded items are NOT returned
        var liveHitHandler = new RouteStubHttpHandler(new List<(string, string)>
        {
            ("itunes.apple.com/search?term=watchmen&media=movie", """{"results":[{"trackId":42,"trackName":"Watchmen","releaseDate":"2009-03-06T00:00:00Z","primaryGenreName":"Action"}]}""")
        });
        using var liveHttp = new HttpClient(liveHitHandler);
        var liveService = new LiveMediaSearchService(liveHttp, _ => null, calculator);
        var cmdHandler = new SearchLiveExternalApisCommandHandler(db, calculator, liveService);

        var liveRes = await cmdHandler.Handle(new SearchLiveExternalApisCommand("watchmen"), CancellationToken.None);
        Assert.False(liveRes.Fallback);
        Assert.Single(liveRes.Items);
        Assert.Equal("movie-itunes-42", liveRes.Items[0].ExternalId);

        // 2. When every live provider returns nothing, seeded DB acts as fallback
        var emptyHandler = new RouteStubHttpHandler(new List<(string, string)>());
        using var emptyHttp = new HttpClient(emptyHandler);
        var emptyService = new LiveMediaSearchService(emptyHttp, _ => null, calculator);
        var fallbackHandler = new SearchLiveExternalApisCommandHandler(db, calculator, emptyService);

        var fallbackRes = await fallbackHandler.Handle(new SearchLiveExternalApisCommand("watchmen"), CancellationToken.None);
        Assert.True(fallbackRes.Fallback);
        Assert.NotEmpty(fallbackRes.Items);
        Assert.Contains(fallbackRes.Items, i => i.Title.Contains("Watchmen", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task LiveMediaSearchService_EnrichesTvSeriesViaMdbListWithRtCriticsRtAudienceMetacriticAndTrakt()
    {
        var handler = new RouteStubHttpHandler(new List<(string, string)>
        {
            ("themoviedb.org", """{"results":[{"id":246,"media_type":"tv","name":"Avatar: The Last Airbender","first_air_date":"2005-02-21","vote_average":8.7,"vote_count":4200,"genre_ids":[16,10759],"poster_path":"/atla.jpg"}]}"""),
            ("api.tvmaze.com/search/shows", """[{"show":{"id":555,"name":"Avatar: The Last Airbender","premiered":"2005-02-21","externals":{"imdb":"tt0417299"},"rating":{"average":8.9},"genres":["Animation"]}}]"""),
            ("api.mdblist.com/tmdb/show/?apikey=mdb", """[{"title":"Avatar: The Last Airbender","year":2005,"ids":{"tmdb":246,"imdb":"tt0417299"},"certification":"TV-Y7-FV","ratings":[{"source":"imdb","value":9.3,"score":93,"votes":390000},{"source":"tomatoes","value":100,"score":100,"votes":68},{"source":"popcorn","value":98,"score":98,"votes":42500},{"source":"metacritic","value":90,"score":90,"votes":28},{"source":"trakt","value":92,"score":92,"votes":54000}]}]""")
        });
        using var http = new HttpClient(handler);
        var keys = new Dictionary<string, string?> { ["TMDB_API_KEY"] = "k", ["MDBLIST_API_KEY"] = "mdb" };
        var service = new LiveMediaSearchService(http, k => keys.GetValueOrDefault(k), new CumulativeRatingCalculator());

        var result = await service.SearchAsync("avatar the last airbender", CancellationToken.None);

        var avatar = Assert.Single(result.Items, i => i.Title == "Avatar: The Last Airbender");
        var sourceIds = avatar.CumulativeRating.Sources.Select(s => s.SourceId).OrderBy(s => s).ToArray();
        Assert.Equal(
            new[] { "imdb", "metacritic", "rotten_tomatoes_audience", "rotten_tomatoes_critics", "tmdb", "trakt", "tvmaze" },
            sourceIds);
        Assert.Equal("TV-Y7-FV", avatar.AgeRating);
        Assert.True(result.Providers["mdblist"].Configured);
        Assert.Equal(1, result.Providers["mdblist"].Count);
    }

    [Fact]
    public async Task AuthCqrs_ExportUserData_AndDeleteAccount_RemovesAllUserDataAndRecalculatesAverage()
    {
        await using var db = CreateInMemoryDbContext();
        var calculator = new CumulativeRatingCalculator();
        var jwt = new JwtTokenService(CreateTestConfiguration());
        await DatabaseSeeder.SeedAsync(db, calculator, jwt);

        var regHandler = new RegisterUserCommandHandler(db, jwt);
        var registered = await regHandler.Handle(
            new RegisterUserCommand("privacy_tester", "privacy@comictraffic.io", "SafePass123!", "Privacy Tester", AcceptedTerms: true),
            CancellationToken.None);

        Assert.Equal("/default-avatar.svg", registered.AvatarUrl);

        var reviewHandler = new SubmitReviewCommandHandler(db, calculator);
        await reviewHandler.Handle(new SubmitReviewCommand(
            registered.Id,
            registered.Username,
            "movie-spiderverse-2023",
            "Spider-Man: Across the Spider-Verse",
            "Movie",
            96,
            "Incredible animation",
            "Pure visual art."
        ), CancellationToken.None);

        var exportHandler = new ExportUserDataQueryHandler(db);
        var exported = await exportHandler.Handle(new ExportUserDataQuery(registered.Id), CancellationToken.None);
        Assert.NotNull(exported);
        Assert.Single(exported!.Reviews);

        var deleteHandler = new DeleteUserAccountCommandHandler(db, jwt, calculator);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            deleteHandler.Handle(new DeleteUserAccountCommand(registered.Id, "WrongPassword!"), CancellationToken.None));

        var deleted = await deleteHandler.Handle(
            new DeleteUserAccountCommand(registered.Id, "SafePass123!"),
            CancellationToken.None);

        Assert.True(deleted.IsSuccessful);
        Assert.Equal(1, deleted.RemovedReviews);
        Assert.Null(await db.Users.FindAsync(registered.Id));
        Assert.Empty(db.Reviews.Where(r => r.UserId == registered.Id));
    }

    [Fact]
    public async Task ReviewsCqrs_ReportReview_AndAuthorDeleteReview_WorkAndEnforceOwnership()
    {
        await using var db = CreateInMemoryDbContext();
        var calculator = new CumulativeRatingCalculator();
        var jwt = new JwtTokenService(CreateTestConfiguration());
        await DatabaseSeeder.SeedAsync(db, calculator, jwt);

        var authorId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();

        var submitHandler = new SubmitReviewCommandHandler(db, calculator);
        var created = await submitHandler.Handle(new SubmitReviewCommand(
            authorId,
            "author_handle",
            "movie-spiderverse-2023",
            "Spider-Man: Across the Spider-Verse",
            "Movie",
            91,
            "Great pacing",
            "Loved every scene."
        ), CancellationToken.None);

        var reportHandler = new ReportReviewCommandHandler(db);
        var report = await reportHandler.Handle(new ReportReviewCommand(
            created.Review.Id,
            "movie-spiderverse-2023",
            otherUserId,
            "CopyrightDMCA",
            "Flagged for review"
        ), CancellationToken.None);
        Assert.Equal("CopyrightDMCA", report.Reason);
        Assert.Equal("Open", report.Status);

        var deleteHandler = new DeleteReviewCommandHandler(db, calculator);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            deleteHandler.Handle(new DeleteReviewCommand(created.Review.Id, otherUserId, "User"), CancellationToken.None));

        bool removed = await deleteHandler.Handle(
            new DeleteReviewCommand(created.Review.Id, authorId, "User"),
            CancellationToken.None);
        Assert.True(removed);
        Assert.Null(await db.Reviews.FindAsync(created.Review.Id));
    }

    [Fact]
    public async Task LiveMediaSearchService_MergesVideoGamesMobileGamesAndBoardGamesWithRealRatings()
    {
        var handler = new RouteStubHttpHandler(new List<(string, string)>
        {
            ("cheapshark.com/api/1.0/deals", """[{"title":"Stardew Valley","gameID":"147800","steamAppID":"413150","steamRatingPercent":"98","steamRatingCount":"680000","metacriticScore":"89","metacriticLink":"/game/pc/stardew-valley","releaseDate":1456444800}]"""),
            ("api.rawg.io/api/games", """{"results":[{"id":654,"slug":"stardew-valley","name":"Stardew Valley","released":"2016-02-26","rating":4.41,"ratings_count":3500,"metacritic":89,"background_image":"https://media.rawg.io/media/games/stardew.jpg","genres":[{"name":"RPG"}],"platforms":[{"platform":{"name":"PC"}}],"esrb_rating":{"name":"Everyone 10+"}}]}"""),
            ("itunes.apple.com/search?term=stardew&media=software", """{"results":[{"trackId":1406710800,"trackName":"Stardew Valley","primaryGenreName":"Games","genreIds":["6014"],"genres":["Games","RPG"],"averageUserRating":4.8,"userRatingCount":215000,"releaseDate":"2018-10-24T07:00:00Z","artistName":"ConcernedApe","artworkUrl512":"https://is1-ssl.mzstatic.com/image/thumb/stardew/512x512bb.jpg","trackViewUrl":"https://apps.apple.com/us/app/stardew-valley/id1406710800"},{"trackId":999,"trackName":"Not A Game App","primaryGenreName":"Utilities","genreIds":["6002"],"averageUserRating":4.2,"userRatingCount":100}]}"""),
            ("boardgamegeek.com/xmlapi2/search", """<items><item type="boardgame" id="332290"><name type="primary" value="Stardew Valley: The Board Game"/></item></items>"""),
            ("boardgamegeek.com/xmlapi2/thing", """<items><item type="boardgame" id="332290"><name type="primary" value="Stardew Valley: The Board Game"/><yearpublished value="2021"/><minplayers value="1"/><maxplayers value="4"/><image>https://cf.geekdo-images.com/svbg.jpg</image><statistics><ratings><usersrated value="9800"/><average value="7.6"/></ratings></statistics></item></items>""")
        });
        using var http = new HttpClient(handler);
        var keys = new Dictionary<string, string?> { ["RAWG_API_KEY"] = "rawg_k", ["BGG_API_TOKEN"] = "bgg_tok" };
        var service = new LiveMediaSearchService(http, k => keys.GetValueOrDefault(k), new CumulativeRatingCalculator());

        var result = await service.SearchAsync("stardew", CancellationToken.None);

        var stardew = Assert.Single(result.Items, i => i.Title == "Stardew Valley");
        Assert.Equal("Game", stardew.MediaType);
        Assert.Equal(
            new[] { "apple_app_store", "metacritic", "rawg", "steam" },
            stardew.CumulativeRating.Sources.Select(s => s.SourceId).OrderBy(s => s).ToArray());
        Assert.DoesNotContain(result.Items, i => i.Title == "Not A Game App");

        var boardGame = Assert.Single(result.Items, i => i.Title == "Stardew Valley: The Board Game");
        Assert.Equal("Game", boardGame.MediaType);
        Assert.Equal(new[] { "bgg" }, boardGame.CumulativeRating.Sources.Select(s => s.SourceId).ToArray());
    }

    [Fact]
    public async Task SubmitReview_SecondSubmissionBySameUserUpdatesExistingReviewInsteadOfAddingOne()
    {
        await using var db = CreateInMemoryDbContext();
        var calculator = new CumulativeRatingCalculator();
        var jwt = new JwtTokenService(CreateTestConfiguration());
        await DatabaseSeeder.SeedAsync(db, calculator, jwt);

        var userId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        var handler = new SubmitReviewCommandHandler(db, calculator);

        var first = await handler.Handle(new SubmitReviewCommand(
            userId, "solo_critic", "movie-the-batman-2022", "The Batman", "Movie", 60, "Meh", "Too long."
        ), CancellationToken.None);
        Assert.False(first.IsUpdate);

        var edited = await handler.Handle(new SubmitReviewCommand(
            userId, "solo_critic", "movie-the-batman-2022", "The Batman", "Movie", 90, "Grew on me", "Rewatch changed my mind."
        ), CancellationToken.None);

        Assert.True(edited.IsUpdate);
        Assert.Equal(first.Review.Id, edited.Review.Id);
        Assert.Equal(1, db.Reviews.Count(r => r.UserId == userId && r.ExternalMediaId == "movie-the-batman-2022"));
        Assert.Equal(90.0, edited.UpdatedCommunityScore);
        Assert.Equal(1, edited.UpdatedCommunityVoteCount);
        Assert.Equal("Grew on me", (await db.Reviews.FindAsync(first.Review.Id))!.Headline);

        // A different user can still add their own review for the same title
        var other = await handler.Handle(new SubmitReviewCommand(
            otherUserId, "other_critic", "movie-the-batman-2022", "The Batman", "Movie", 70, "Solid", "Good noir."
        ), CancellationToken.None);
        Assert.False(other.IsUpdate);
        Assert.Equal(2, other.UpdatedCommunityVoteCount);
        Assert.Equal(80.0, other.UpdatedCommunityScore);
    }

    [Fact]
    public async Task PersistedUserReviewRatings_OverlayOntoCatalogAndLiveSearchResults()
    {
        await using var db = CreateInMemoryDbContext();
        var calculator = new CumulativeRatingCalculator();
        var jwt = new JwtTokenService(CreateTestConfiguration());
        await DatabaseSeeder.SeedAsync(db, calculator, jwt);

        var user1 = Guid.NewGuid();
        var user2 = Guid.NewGuid();
        var submitHandler = new SubmitReviewCommandHandler(db, calculator);

        // 1. Submit two reviews for a live-searched game NOT present in seeded media_items
        var r1 = await submitHandler.Handle(new SubmitReviewCommand(
            user1, "player_one", "cheapshark-steam-413150", "Stardew Valley", "Game", 80,
            "Cozy classic", "Hours fly by."
        ), CancellationToken.None);
        var r2 = await submitHandler.Handle(new SubmitReviewCommand(
            user2, "player_two", "cheapshark-steam-413150", "Stardew Valley", "Game", 100,
            "Masterpiece", "Best farming RPG ever made."
        ), CancellationToken.None);

        Assert.Equal(90.0, r2.UpdatedCommunityScore);
        Assert.Equal(2, r2.UpdatedCommunityVoteCount);

        // 2. Live search overlays persisted community ratings onto the returned live item
        var handler = new RouteStubHttpHandler(new List<(string, string)>
        {
            ("cheapshark.com/api/1.0/deals", """[{"title":"Stardew Valley","gameID":"147800","steamAppID":"413150","steamRatingPercent":"98","steamRatingCount":"680000","metacriticScore":"89","releaseDate":1456444800}]""")
        });
        using var http = new HttpClient(handler);
        var liveService = new LiveMediaSearchService(http, _ => null, calculator);
        var searchHandler = new SearchLiveExternalApisCommandHandler(db, calculator, liveService);

        var liveRes = await searchHandler.Handle(new SearchLiveExternalApisCommand("stardew valley"), CancellationToken.None);
        var liveStardew = Assert.Single(liveRes.Items, i => i.Title == "Stardew Valley");
        var communitySrc = Assert.Single(liveStardew.CumulativeRating.Sources, s => s.SourceId == "comictraffic_community");
        Assert.Equal(90.0, communitySrc.NormalizedScore);
        Assert.Equal(2, communitySrc.VoteCount);

        // 3. Seeded catalog query also overlays persisted ratings accurately
        var catalogHandler = new GetMediaCatalogQueryHandler(db, calculator);
        var catalogGames = await catalogHandler.Handle(new GetMediaCatalogQuery(MediaType: "Game"), CancellationToken.None);
        var catalogStardew = Assert.Single(catalogGames, g => g.Title == "Stardew Valley");
        var catCommunitySrc = Assert.Single(catalogStardew.CumulativeRating.Sources, s => s.SourceId == "comictraffic_community");
        Assert.Equal(90.0, catCommunitySrc.NormalizedScore);
        Assert.Equal(2, catCommunitySrc.VoteCount);

        // 4. GetAllReviewsQuery returns persisted reviews
        var allReviews = await new GetAllReviewsQueryHandler(db).Handle(new GetAllReviewsQuery(50), CancellationToken.None);
        Assert.True(allReviews.Count >= 2);
    }
}
