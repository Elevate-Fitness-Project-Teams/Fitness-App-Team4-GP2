using BuildingBlocks.Shared.Results;
using MediatR;
using ProgressService.Domain.Contracts;
using ProgressService.Domain.Entities;

namespace ProgressService.Features.ViewProgressStats
{
    public class ViewProgressStatsHandler : IRequestHandler<ViewProgressStatsQuery, Result<ViewProgressStatsResponse>>
    {
        private readonly IUnitOfWork _unitOfWork;

        public ViewProgressStatsHandler(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }
        public async Task<Result<ViewProgressStatsResponse>> Handle(ViewProgressStatsQuery request, CancellationToken cancellationToken)
        {
            var userId = request.UserId;
            var user = await _unitOfWork.GetRepository<UserReadModel, int>().GetOneAsync(x => x.UserId == userId);
            if (user is null)
                return Error.NotFound("NotFound", "RES_USER_NOT_FOUND.");

            // Statistics and streak rows are only created on the first completed workout,
            // so a new user has none yet: report zeros instead of a 404.
            var statistics = await _unitOfWork.GetRepository<UserStatistic, int>().GetOneAsync(x => x.UserId == userId);
            var streaks = await _unitOfWork.GetRepository<Streak, int>().GetOneAsync(x => x.UserId == userId);

            var response = new ViewProgressStatsResponse
            {
                TotalWorkouts = statistics?.TotalWorkouts ?? 0,
                TotalCaloriesBurned = statistics?.TotalCaloriesBurned ?? 0,
                TotalWeightLost = statistics?.TotalWeightLost ?? 0,
                CurrentStreak = streaks?.CurrentStreak ?? 0,
                LongestStreak = streaks?.LongestStreak ?? 0
            };

            return response;
        }
        }
}
