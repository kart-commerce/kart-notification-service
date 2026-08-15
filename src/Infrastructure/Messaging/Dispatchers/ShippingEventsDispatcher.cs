using Kart.Notification.Application.Common;
using Kart.Notification.Application.Common.Interfaces;
using Kart.Notification.Application.Features.ProcessNotificationTrigger;
using Kart.Notification.Domain.Catalog;
using Kart.Shared.Observability;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kart.Notification.Infrastructure.Messaging.Dispatchers;

/// <summary>NOTIF-7's `ShipmentDispatched` leg - resolves `userId` via `order_user_index` and seeds `tracking_order_index` for the later `DeliveryStatusUpdated` two-hop chain.</summary>
public static class ShippingEventsDispatcher
{
    public static async Task<NotificationDispatchOutcome> DispatchAsync(
        string routingKey, ReadOnlyMemory<byte> body, IServiceProvider sp, int retryCount, CancellationToken cancellationToken)
    {
        // business-flows.md flow #8 "Shipping, Warehouse & Fulfillment" - no upstream service has
        // instrumented this flow yet (checkpoint-logging-standard.md rollout table), so there is no
        // originating literal to reuse; derived directly from that flow's own title.
        using var _ = KartFlowContext.Push(FlowNames.ShippingWarehouseFulfillment);

        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(ShippingEventsDispatcher));
        var payload = DispatcherSupport.Deserialize<ShipmentDispatchedPayload>(body);
        logger.LogInformation("Stage {Stage}: ShipmentDispatched consumed by notification-service for order {OrderId} tracking {TrackingId}", "NotificationTriggerConsumed", payload.OrderId, payload.TrackingId);

        var resolver = sp.GetRequiredService<IUserIdResolutionService>();

        var userId = await resolver.ResolveUserIdByOrderIdAsync(payload.OrderId, cancellationToken);
        if (userId is null)
        {
            logger.LogInformation("Stage {Stage}: userId not yet resolvable for order {OrderId}, requeuing ShipmentDispatched for retry", "UserIdResolutionPendingRetryScheduled", payload.OrderId);
            return NotificationDispatchOutcome.RetryTransient;
        }

        await resolver.SeedTrackingOrderIndexAsync(payload.TrackingId, payload.OrderId, cancellationToken);
        logger.LogInformation("Stage {Stage}: tracking_order_index seeded for tracking {TrackingId} order {OrderId}", "TrackingOrderIndexPersisted", payload.TrackingId, payload.OrderId);

        var sender = sp.GetRequiredService<ISender>();
        logger.LogInformation("Stage {Stage}: dispatching ProcessNotificationTriggerCommand for eventId {EventId} user {UserId}", "ProcessNotificationTriggerCommandDispatched", payload.EventId, userId.Value);
        var result = await sender.Send(
            new ProcessNotificationTriggerCommand(payload.EventId, userId.Value, TriggeringEventType.ShipmentDispatched, retryCount), cancellationToken);
        return result.ToOutcome();
    }
}
