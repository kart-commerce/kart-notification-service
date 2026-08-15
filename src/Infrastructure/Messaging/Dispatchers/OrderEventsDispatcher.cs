using Kart.Notification.Application.Common;
using Kart.Notification.Application.Common.Interfaces;
using Kart.Notification.Application.Features.ProcessNotificationTrigger;
using Kart.Notification.Domain.Catalog;
using Kart.Notification.Infrastructure.Messaging;
using Kart.Shared.Observability;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kart.Notification.Infrastructure.Messaging.Dispatchers;

/// <summary>
/// NOTIF-5's `OrderCreated` leg (Tier 1, seeds `order_user_index`) and NOTIF-6's four Tier-2
/// order-lifecycle events, sharing `notification.order-events.queue` per the manifest's `order.*`
/// wildcard binding (event-contract.md).
/// </summary>
public static class OrderEventsDispatcher
{
    // Which of order-service's own event types it tags as the customer-facing purchase journey vs.
    // admin/back-office order management - mirrors kart-order-service's own
    // OutboxRelayHostedService.ShoppingJourneyEventTypes exactly (checkpoint-logging-standard.md:
    // this service's Flow tag per consumed message should reuse the originating flow already
    // determined upstream, not guess a new one).
    private static readonly HashSet<string> ShoppingJourneyEventTypes = [TriggeringEventType.OrderCreated, TriggeringEventType.OrderConfirmed];

    public static async Task<NotificationDispatchOutcome> DispatchAsync(
        string routingKey, ReadOnlyMemory<byte> body, IServiceProvider sp, int retryCount, CancellationToken cancellationToken)
    {
        var sender = sp.GetRequiredService<ISender>();
        var resolver = sp.GetRequiredService<IUserIdResolutionService>();
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(OrderEventsDispatcher));

        if (routingKey == "order.order.created")
        {
            using var _ = KartFlowContext.Push(FlowNames.NormalShoppingPurchaseJourney);

            var payload = DispatcherSupport.Deserialize<OrderCreatedPayload>(body);
            logger.LogInformation("Stage {Stage}: OrderCreated consumed by notification-service for order {OrderId} user {UserId}", "NotificationTriggerConsumed", payload.OrderId, payload.UserId);

            await resolver.SeedOrderUserIndexAsync(payload.OrderId, payload.UserId, cancellationToken);
            logger.LogInformation("Stage {Stage}: order_user_index seeded for order {OrderId} user {UserId}", "OrderUserIndexPersisted", payload.OrderId, payload.UserId);

            logger.LogInformation("Stage {Stage}: dispatching ProcessNotificationTriggerCommand for eventId {EventId} user {UserId}", "ProcessNotificationTriggerCommandDispatched", payload.EventId, payload.UserId);
            var result = await sender.Send(
                new ProcessNotificationTriggerCommand(payload.EventId, payload.UserId, TriggeringEventType.OrderCreated, retryCount), cancellationToken);
            return result.ToOutcome();
        }

        var eventType = routingKey switch
        {
            "order.order.confirmed" => TriggeringEventType.OrderConfirmed,
            "order.order.cancelled" => TriggeringEventType.OrderCancelled,
            "order.order.compensation-triggered" => TriggeringEventType.OrderCompensationTriggered,
            "order.order.delivered" => TriggeringEventType.OrderDelivered,
            _ => null,
        };

        if (eventType is null)
        {
            logger.LogWarning("Stage {Stage}: unrecognized routing key {RoutingKey} on notification.order-events.queue", "UnrecognizedRoutingKeyRejected", routingKey);
            throw new InvalidOperationException($"Unrecognized routing key '{routingKey}' on notification.order-events.queue.");
        }

        using var flowScope = KartFlowContext.Push(ShoppingJourneyEventTypes.Contains(eventType) ? FlowNames.NormalShoppingPurchaseJourney : FlowNames.OrderManagementAdmin);

        var lifecyclePayload = DispatcherSupport.Deserialize<OrderLifecyclePayload>(body);
        logger.LogInformation("Stage {Stage}: {EventType} consumed by notification-service for order {OrderId}", "NotificationTriggerConsumed", eventType, lifecyclePayload.OrderId);

        var userId = await resolver.ResolveUserIdByOrderIdAsync(lifecyclePayload.OrderId, cancellationToken);
        if (userId is null)
        {
            // ADR-0020: the seeding OrderCreated event hasn't been consumed yet - transient, not
            // permanent. Requeue onto this event's own already-modeled retry ladder.
            logger.LogInformation("Stage {Stage}: userId not yet resolvable for order {OrderId}, requeuing {EventType} for retry", "UserIdResolutionPendingRetryScheduled", lifecyclePayload.OrderId, eventType);
            return NotificationDispatchOutcome.RetryTransient;
        }

        logger.LogInformation("Stage {Stage}: dispatching ProcessNotificationTriggerCommand for eventId {EventId} user {UserId}", "ProcessNotificationTriggerCommandDispatched", lifecyclePayload.EventId, userId.Value);
        var lifecycleResult = await sender.Send(
            new ProcessNotificationTriggerCommand(lifecyclePayload.EventId, userId.Value, eventType, retryCount), cancellationToken);
        return lifecycleResult.ToOutcome();
    }
}
