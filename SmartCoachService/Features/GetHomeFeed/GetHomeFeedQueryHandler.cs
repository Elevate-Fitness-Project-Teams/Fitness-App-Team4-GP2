using BuildingBlocks.Shared.Results;
using MediatR;
using SmartCoachService.Domain.Contracts;
using SmartCoachService.Infrastructure.Persistence.Integrations;

namespace SmartCoachService.Features.GetHomeFeed
{
    /// <summary>
    /// Cache-first edge aggregator for the Home Feed (User Story 7.3), backed by Redis.
    ///  - Cache hit (key present and not expired): return the cached feed directly.
    ///  - Cache miss/expired: aggregate a fresh payload from Profile, FCE, Workout,
    ///    Nutrition and Progress, write it to the cache with a TTL, and return it.
    ///  - A downstream service is unavailable: its section is left out and the rest of the
    ///    feed is returned; such a partial feed is cached only briefly. Only when every
    ///    downstream service is unavailable is the answer 503 SRV_SERVICE_UNAVAILABLE.
    ///
    /// A Redis outage degrades to a cache miss (see <see cref="ICacheService"/>), so the
    /// endpoint keeps serving freshly aggregated data instead of failing.
    /// </summary>
    public class GetHomeFeedQueryHandler : IRequestHandler<GetHomeFeedQuery, Result<HomeFeedResponse>>
    {
        private static readonly TimeSpan CacheTtl = TimeSpan.FromHours(1);
        // A partial feed is retried soon, so a recovered service shows up without waiting an hour.
        private static readonly TimeSpan PartialFeedCacheTtl = TimeSpan.FromSeconds(30);
        private const string CacheKeyPrefix = "smartcoach:homefeed:";

        private readonly ICacheService _cache;
        private readonly ProfileClient _profileClient;
        private readonly FceClient _fceClient;
        private readonly WorkoutClient _workoutClient;
        private readonly NutritionClient _nutritionClient;
        private readonly ProgressClient _progressClient;
        private readonly ILogger<GetHomeFeedQueryHandler> _logger;

        public GetHomeFeedQueryHandler(
            ICacheService cache,
            ProfileClient profileClient,
            FceClient fceClient,
            WorkoutClient workoutClient,
            NutritionClient nutritionClient,
            ProgressClient progressClient,
            ILogger<GetHomeFeedQueryHandler> logger)
        {
            _cache = cache;
            _profileClient = profileClient;
            _fceClient = fceClient;
            _workoutClient = workoutClient;
            _nutritionClient = nutritionClient;
            _progressClient = progressClient;
            _logger = logger;
        }

        public async Task<Result<HomeFeedResponse>> Handle(GetHomeFeedQuery request, CancellationToken cancellationToken)
        {
            var cacheKey = CacheKeyPrefix + request.UserId;

            // AC #1 - cache hit: return the cached feed directly.
            var cached = await _cache.GetAsync<HomeFeedResponse>(cacheKey, cancellationToken);
            if (cached is not null)
                return cached;

            // AC #2/#3 - cache miss/expired: aggregate a fresh payload in parallel.
            var profileTask = _profileClient.GetProfileAsync(cancellationToken);
            var metricsTask = _fceClient.GetMetricsAsync(request.UserId, cancellationToken);
            var workoutTask = _workoutClient.GetWorkOutsAsync(cancellationToken);
            var nutritionTask = _nutritionClient.GetMealRecommendationsAsync(request.UserId, cancellationToken);
            var progressTask = _progressClient.GetProgressStatsAsync(request.UserId, cancellationToken);

            // A 4xx arrives as null (healthy service, no data yet). An outage (unreachable,
            // timed out, 5xx) throws; it now costs only that service's section instead of
            // turning the whole Home page into a 503.
            var unavailable = new List<string>();
            var profile = await SectionOrNull(profileTask, "profile", unavailable, request.UserId);
            var metrics = await SectionOrNull(metricsTask, "metrics", unavailable, request.UserId);
            var workouts = await SectionOrNull(workoutTask, "workouts", unavailable, request.UserId);
            var nutrition = await SectionOrNull(nutritionTask, "nutrition", unavailable, request.UserId);
            var progress = await SectionOrNull(progressTask, "progress", unavailable, request.UserId);

            if (unavailable.Count == 5)
                return Error.ServiceUnavailable(
                    "SRV_SERVICE_UNAVAILABLE",
                    "The services required to build the home feed are unavailable.");

            var feed = new HomeFeedResponse(
                Profile: profile is null ? null : new HomeFeedProfileSection(
                    DisplayName: $"{profile.FirstName} {profile.LastName}".Trim(),
                    ProfilePictureUrl: profile.ProfilePictureUrl,
                    Height: profile.FceProfile?.Height,
                    Weight: profile.FceProfile?.Weight),
                Metrics: metrics is null ? null : new HomeFeedMetricsSection(
                    metrics.Bmr,
                    metrics.Tdee,
                    metrics.CalorieTarget),
                SuggestedWorkouts: workouts?
                    .Select(w => new HomeFeedWorkoutItem(
                        w.WorkoutId,
                        w.Name,
                        w.Category,
                        w.DurationInMinutes,
                        w.Difficulty))
                    .ToList() ?? new List<HomeFeedWorkoutItem>(),
                Nutrition: nutrition is null ? null : new HomeFeedNutritionSection(
                    DailyGoalCalories: nutrition.UserDailyGoalCalories,
                    RecommendedMeals: nutrition.RecommendedMeals.Items
                        .Select(m => new HomeFeedMealItem(
                            m.MealId,
                            m.Name,
                            m.Type,
                            m.Calories,
                            m.Protein))
                        .ToList()),
                Progress: progress is null ? null : new HomeFeedProgressSection(
                    progress.TotalWorkouts,
                    progress.TotalCaloriesBurned,
                    progress.TotalWeightLost,
                    progress.CurrentStreak,
                    progress.LongestStreak),
                GeneratedAt: DateTime.UtcNow);

            // Upsert the aggregated feed into Redis with a sliding-window TTL.
            await _cache.SetAsync(cacheKey, feed, unavailable.Count == 0 ? CacheTtl : PartialFeedCacheTtl, cancellationToken);

            return feed;
        }

        private async Task<T?> SectionOrNull<T>(Task<T?> task, string section, List<string> unavailable, Guid userId)
            where T : class
        {
            try
            {
                return await task;
            }
            catch (DownstreamUnavailableException ex)
            {
                // DownstreamHttp has already logged the status code / exception.
                _logger.LogWarning(
                    "Home feed for {UserId}: {Section} section omitted, {Uri} is unavailable.",
                    userId, section, ex.Uri);
                unavailable.Add(section);
                return null;
            }
        }
    }
}
