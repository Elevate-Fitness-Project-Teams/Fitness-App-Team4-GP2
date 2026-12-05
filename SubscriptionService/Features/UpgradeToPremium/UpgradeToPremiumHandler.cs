using BuildingBlocks.Contracts.Subscription;
using BuildingBlocks.Shared.Results;
using MassTransit;
using MassTransit.Courier.Contracts;
using MediatR;
using SubscriptionService.Domain.Contracts;
using SubscriptionService.Domain.Contracts.Repositories;
using SubscriptionService.Domain.Entities;
using SubscriptionService.Features.GetSubscriptionStatus;

namespace SubscriptionService.Features.UpgradeToPremium
{


    public class UpgradeToPremiumHandler : IRequestHandler<UpgradeToPremiumCommand, Result<SubscriptionStatusResponse>>
    {
        private const int MaxDurationMonths = 12;
        
        private readonly IPublishEndpoint _publishEndpoint;
        private readonly IGenericRepository<UserSubscription> _subscriptionRepository;
        private readonly IGenericRepository<BillingLog> _billingLogRepository;
        private readonly IBillingService _billingService;

        public UpgradeToPremiumHandler(IGenericRepository<UserSubscription> subscriptionRepository
            , IGenericRepository<BillingLog> billingLogRepository
            , IPublishEndpoint publishEndpoint
            ,IBillingService billingService)
        { 
             _publishEndpoint = publishEndpoint;
            _subscriptionRepository = subscriptionRepository;
            _billingLogRepository = billingLogRepository;
            _billingService = billingService;
        }

        public async Task<Result<SubscriptionStatusResponse>> Handle(UpgradeToPremiumCommand request, CancellationToken cancellationToken)
        {
            var userId = request.UserId;

            // Validate before charging: an out-of-range duration used to reach AddMonths and fail with a 500.
            if (request.Tier != SubscriptionTier.Premium)
                return Error.Validation("VAL_INVALID_TIER", "Only the Premium tier can be purchased.");
            if (request.DurationMonths < 1 || request.DurationMonths > MaxDurationMonths)
                return Error.Validation("VAL_INVALID_DURATION", $"DurationMonths must be between 1 and {MaxDurationMonths}.");

            var BillingAuth = await _billingService.AuthorizeAsync(userId , request.Tier , request.DurationMonths);
            if (!BillingAuth.IsSuccess)
                return Error.Failure("Failure", "SRV_DATABASE_ERROR");
            
            try
            {
                var now = DateTime.UtcNow;
                var tier = request.Tier;
                var status = "Active";

                var subscription = await _subscriptionRepository.GetOneAsync(x=>x.UserId == userId);

                // Extending an active subscription of the same tier adds the purchased months to
                // the current expiry; starting from "now" would throw away time the user already paid for.
                var extendsCurrent = subscription is not null
                    && subscription.Status == "Active"
                    && subscription.Tier == tier
                    && subscription.ExpiresAt > now;
                var startFrom = extendsCurrent ? subscription!.ExpiresAt : now;
                var expiresAt = startFrom.AddMonths(request.DurationMonths);
                var billingLog = new BillingLog
                {
                    UserId = userId,
                    ReferenceId = BillingAuth.ReferenceId,
                    Amount = BillingAuth.Amount,
                    Currency = BillingAuth.Currency,
                    PaymentStatus = "Success",
                    Timestamp = DateTime.UtcNow
                };

                _billingLogRepository.Add(billingLog);

                if(subscription is not null)
                {
                    if (!extendsCurrent)
                        subscription.StartsAt = now;
                    subscription.Tier = request.Tier;
                    subscription.Status = status;
                    subscription.ExpiresAt = expiresAt;
                    subscription.UpdatedAt = now;
                    // A paid upgrade or extension turns renewal (back) on, which is what makes
                    // a later cancel meaningful.
                    subscription.AutoRenew = true;
                }
                else
                {
                    subscription = new UserSubscription
                    {
                        UserId = userId,
                        Tier = request.Tier,
                        Status = status,
                        StartsAt = now,
                        UpdatedAt = now,
                        ExpiresAt = expiresAt,
                        AutoRenew = true
                    };
                    _subscriptionRepository.Add(subscription);
                }
                await _subscriptionRepository.SaveChangesAsync();

                await _publishEndpoint.Publish(new SubscriptionUpgradedEvent
                {
                    UserId = userId,
                    Plan = tier.ToString(),
                    IsPremium = true,
                    UpgradedAt = now
                });

                return new SubscriptionStatusResponse(tier.ToString(), status, expiresAt, now, true);

            }
            catch (Exception e)
            {
                throw new Exception($"Error upgrading user {request.UserId} to premium: {e.Message}", e);
            }
        }
    }
}
