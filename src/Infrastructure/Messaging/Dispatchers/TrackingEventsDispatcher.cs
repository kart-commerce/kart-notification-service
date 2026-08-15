using Kart.Notification.Application.Common;
using Kart.Notification.Application.Common.Interfaces;
using Kart.Notification.Application.Features.ProcessNotificationTrigger;
using Kart.Notification.Domain.Catalog;
using Kart.Shared.Observability;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kart.Notification.Infrastructure.Messaging.Dispatchers;

/// <summary>NOTIF-7's `DeliveryStatusUpdated` leg - the one triggering event carrying neither `userId` nor `orderId`, resolved via the full two-hop chain `tracking_order_index -> order_user_index` (ADR-0020).</summary>
public static class TrackingEventsDispatcher
{
    public static async Task<NotificationDispatchOutcome> DispatchAsync(
        string routingKey, ReadOnlyMemory<byte> body, IServiceProvider sp, int retryCount, CancellationToken cancellationToken)
    {
        // Same flow as ShippingEventsDispatcher (business-flows.md flow #8) - both legs of the
        // shipment/delivery-tracking chain.
        using var _ = KartFlowContext.Push(FlowNames.ShippingWarehouseFulfillment);

        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(TrackingEventsDispatcher));
        var payload = DispatcherSupport.Deserialize<DeliveryStatusUpdatedPayload>(body);
        logger.LogInformation("Stage {Stage}: DeliveryStatusUpdated consumed by notification-service for tracking {TrackingId}", "NotificationTriggerConsumed", payload.TrackingId);

        var resolver = sp.GetRequiredService<IUserIdResolutionService>();

        var userId = await resolver.ResolveUserIdByTrackingIdAsync(payload.TrackingId, cancellationToken);
        if (userId is null)
        {
            logger.LogInformation("Stage {Stage}: userId not yet resolvable for tracking {TrackingId}, requeuing DeliveryStatusUpdated for retry", "UserIdResolutionPendingRetryScheduled", payload.TrackingId);
            return NotificationDispatchOutcome.RetryTransient;
        }

        var sender = sp.GetRequiredService<ISender>();
        logger.LogInformation("Stage {Stage}: dispatching ProcessNotificationTriggerCommand for eventId {EventId} user {UserId}", "ProcessNotificationTriggerCommandDispatched", payload.EventId, userId.Value);
        var result = await sender.Send(
            new ProcessNotificationTriggerCommand(payload.EventId, userId.Value, TriggeringEventType.DeliveryStatusUpdated, retryCount), cancellationToken);
        return result.ToOutcome();
    }
}
