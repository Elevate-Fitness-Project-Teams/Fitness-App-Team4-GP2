namespace SubscriptionService.Features.GetSubscriptionStatus
{
    // AutoRenew = false on an Active subscription means the user cancelled: access continues
    // until ExpiresAt and the subscription is not renewed.
    public record SubscriptionStatusResponse(string Tier , string Status , DateTime? ExpiresAt , DateTime? UpdatedAt, bool AutoRenew = false);
    
}