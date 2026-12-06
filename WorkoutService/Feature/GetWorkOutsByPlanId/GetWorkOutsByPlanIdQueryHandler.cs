using MediatR;
using Microsoft.EntityFrameworkCore;
using WorkoutService.BuildingBlock.HandlersResponse;
using WorkoutService.Domain.Entities;
using WorkoutService.Domain.Enums;
using WorkoutService.Feature.GetWorkOutsByPlanId.Dtos__ViewModels;
using WorkoutService.Infrastructure.Persistence.Repositries;

namespace WorkoutService.Feature.GetWorkOutsByPlanId
{
    public class GetWorkOutsByPlanIdQueryHandler : IRequestHandler<GetWorkOutsByPlanIdQuery, HandlerResponse<List<WorkoutByPlanDto>>>
    {
        private readonly IGenericRepository<Workout> workOutRepository;

        public GetWorkOutsByPlanIdQueryHandler(IGenericRepository<Workout> workOutRepository)
        {
            this.workOutRepository = workOutRepository;
        }
        public async Task<HandlerResponse<List<WorkoutByPlanDto>>> Handle(GetWorkOutsByPlanIdQuery request, CancellationToken cancellationToken)
        {
            if(string.IsNullOrEmpty(request.PlanId))
            {
                return HandlerResponseFactory.Failure<List<WorkoutByPlanDto>>(HandlerErrorCodesEnum.PlanIdISNull);
            }

            var workouts = await Project(workOutRepository.GetTable().Where(w => w.PlanId == request.PlanId))
                .ToListAsync(cancellationToken);

            // FCE assigns plans from its own catalogue ("get-fitter-hard"), which shares no IDs
            // with this service ("plan-foundation"). Resolve such IDs through the plan's goal so
            // the user's assigned plan shows the workouts that serve that goal.
            if (!workouts.Any() && FcePlanIdMapper.TryGetGoal(request.PlanId, out var goal))
            {
                var table = workOutRepository.GetTable();
                var byGoal = table.Where(w => w.WorkoutPlan.Goal == goal);
                if (!await byGoal.AnyAsync(cancellationToken))
                    // Goals with no dedicated programme here (flexibility, learning the basics)
                    // fall back to the beginner programmes.
                    byGoal = table.Where(w => w.WorkoutPlan.Difficulty == WorkOutPlanDifficulty.beginner);

                workouts = await Project(byGoal).ToListAsync(cancellationToken);
            }

            if (!workouts.Any())
            {
               return HandlerResponseFactory.Failure<List<WorkoutByPlanDto>>(HandlerErrorCodesEnum.NotFoundAnyWorkOutsForThisPlan);
            }

            return HandlerResponseFactory.Success(workouts);
        }

        private static IQueryable<WorkoutByPlanDto> Project(IQueryable<Workout> source) =>
            source
                .OrderBy(w => w.WorkoutId)
                .Select(w => new WorkoutByPlanDto
                {
                    WorkoutId = w.WorkoutId,
                    PlanId = w.PlanId,
                    WorkoutName = w.Name,
                    WorkoutCategory = w.Category,
                    WorkoutDifficulty = w.Difficulty,
                    DurationInMinutes = w.DurationInMinutes,
                    PlanName=w.WorkoutPlan.Name,
                    PlanDescription=w.WorkoutPlan.Description,
                    PlanGoal=w.WorkoutPlan.Goal,
                    PlanStatus=w.WorkoutPlan.Status
                });
    }
}
