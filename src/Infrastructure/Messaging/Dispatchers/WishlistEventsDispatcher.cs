using Kart.Notification.Application.Common;
using Kart.Notification.Application.Features.ProcessNotificationTrigger;
using Kart.Notification.Domain.Catalog;
using Kart.Shared.Observability;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kart.Notification.Infrastructure.Messaging.Dispatchers;

/// <summary>NOTIF-9's `WishlistPriceAlertTriggered` leg (Tier 3) - carries `userId` directly.</summary>
public static class WishlistEventsDispatcher
{
    public static async Task<NotificationDispatchOutcome> DispatchAsync(
        string routingKey, ReadOnlyMemory<byte> body, IServiceProvider sp, int retryCount, CancellationToken cancellationToken)
    {
        // business-flows.md flow #13 "Wishlist & Saved Items" ("Price Drop Notification" step) - no
        // upstream service has instrumented this flow yet, derived directly from its own title.
        using var _ = KartFlowContext.Push(FlowNames.WishlistSavedItems);

        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(WishlistEventsDispatcher));
        var payload = DispatcherSupport.Deserialize<WishlistPriceAlertTriggeredPayload>(body);
        logger.LogInformation("Stage {Stage}: WishlistPriceAlertTriggered consumed by notification-service for user {UserId}", "NotificationTriggerConsumed", payload.UserId);

        var sender = sp.GetRequiredService<ISender>();
        logger.LogInformation("Stage {Stage}: dispatching ProcessNotificationTriggerCommand for eventId {EventId} user {UserId}", "ProcessNotificationTriggerCommandDispatched", payload.EventId, payload.UserId);
        var result = await sender.Send(
            new ProcessNotificationTriggerCommand(payload.EventId, payload.UserId, TriggeringEventType.WishlistPriceAlertTriggered, retryCount), cancellationToken);
        return result.ToOutcome();
    }
}
