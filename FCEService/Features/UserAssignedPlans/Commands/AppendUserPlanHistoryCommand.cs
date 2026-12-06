using BuildingBlocks.Shared.Results;
using FCEService.Domain.Entities;
using FCEService.Domain.Interfaces;
using MediatR;

namespace FCEService.Features.UserAssignedPlans.Commands
{
    public sealed record AppendUserPlanHistoryCommand(
         Guid UserId, string PlanId, DateTime AssignedAt, DateTime? EndedAt, string? ReasonForChange= null)
         : IRequest<Result>;

    public sealed class AppendUserPlanHistoryHandler(IFceUnitOfWork uow)
        : IRequestHandler<AppendUserPlanHistoryCommand, Result>
    {
        public async Task<Result> Handle(AppendUserPlanHistoryCommand command, CancellationToken ct)
        {
            var repository = uow.GetRepository<UserPlanHistory>(); 

            var entry = new UserPlanHistory
            {
                UserId = command.UserId,
                PlanId = command.PlanId,
                AssignedAt = command.AssignedAt,
                EndedAt = command.EndedAt,
                // The column is NOT NULL; callers that have no reason (e.g. the weight-change
                // consumer) must not turn a plan change into a 500.
                ReasonForChange = string.IsNullOrWhiteSpace(command.ReasonForChange)
                    ? "Not specified"
                    : command.ReasonForChange
            };

            await repository.AddAsync(entry, ct);
            await uow.SaveChangesAsync(ct);

            return Result.OK();
        }
    }
}
