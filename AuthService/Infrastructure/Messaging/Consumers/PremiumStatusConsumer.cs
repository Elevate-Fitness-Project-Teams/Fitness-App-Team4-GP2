using AuthService.Infrastructure.Persistence;
using BuildingBlocks.Contracts.Subscription;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace AuthService.Infrastructure.Messaging.Consumers
{
    /// <summary>
    /// Keeps <c>ApplicationUser.IsPremium</c> in step with SubscriptionService, so the
    /// <c>isPremium</c> claim in newly issued access tokens (and the gateway's rate-limit tier)
    /// reflects a paid upgrade. The class name gives this consumer its own queue
    /// ("PremiumStatus"), separate from ProfileService's SubscriptionUpgradedConsumer,
    /// so both services receive every event.
    /// </summary>
    public class PremiumStatusConsumer : IConsumer<SubscriptionUpgradedEvent>
    {
        private readonly AuthDbContext _db;
        private readonly ILogger<PremiumStatusConsumer> _logger;

        public PremiumStatusConsumer(AuthDbContext db, ILogger<PremiumStatusConsumer> logger)
        {
            _db = db;
            _logger = logger;
        }

        public async Task Consume(ConsumeContext<SubscriptionUpgradedEvent> context)
        {
            var message = context.Message;
            var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == message.UserId, context.CancellationToken);
            if (user is null)
            {
                _logger.LogWarning("SubscriptionUpgradedEvent for unknown user {UserId}; ignored.", message.UserId);
                return;
            }

            if (user.IsPremium == message.IsPremium)
                return;

            user.IsPremium = message.IsPremium;
            await _db.SaveChangesAsync(context.CancellationToken);
            _logger.LogInformation("Set IsPremium={IsPremium} for user {UserId}.", message.IsPremium, message.UserId);
        }
    }
}
