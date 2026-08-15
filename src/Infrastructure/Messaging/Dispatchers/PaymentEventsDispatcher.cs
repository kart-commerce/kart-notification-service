using Kart.Notification.Application.Common;
using Kart.Notification.Application.Common.Interfaces;
using Kart.Notification.Application.Features.ProcessNotificationTrigger;
using Kart.Notification.Domain.Catalog;
using Kart.Shared.Observability;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kart.Notification.Infrastructure.Messaging.Dispatchers;

/// <summary>NOTIF-5's three Tier-1 payment events, sharing `notification.payment-events.queue` per the manifest's `payment.*` wildcard binding.</summary>
public static class PaymentEventsDispatcher
{
    // Mirrors kart-payment-service's own OutboxRelayHostedService/ReadModelProjectionConsumerHostedService
    // ShoppingJourneyEventTypes exactly - PaymentCompleted/PaymentFailed are the customer-facing
    // purchase-journey checkpoints; RefundIssued is the fraud/payment-processing flow's own event.
    private static readonly HashSet<string> ShoppingJourneyEventTypes = [TriggeringEventType.PaymentCompleted, TriggeringEventType.PaymentFailed];

    public static async Task<NotificationDispatchOutcome> DispatchAsync(
        string routingKey, ReadOnlyMemory<byte> body, IServiceProvider sp, int retryCount, CancellationToken cancellationToken)
    {
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(PaymentEventsDispatcher));

        var eventType = routingKey switch
        {
            "payment.intent.completed" => TriggeringEventType.PaymentCompleted,
            "payment.intent.failed" => TriggeringEventType.PaymentFailed,
            "payment.refund.issued" => TriggeringEventType.RefundIssued,
            _ => null,
        };

        if (eventType is null)
        {
            logger.LogWarning("Stage {Stage}: unrecognized routing key {RoutingKey} on notification.payment-events.queue", "UnrecognizedRoutingKeyRejected", routingKey);
            throw new InvalidOperationException($"Unrecognized routing key '{routingKey}' on notification.payment-events.queue.");
        }

        using var _ = KartFlowContext.Push(ShoppingJourneyEventTypes.Contains(eventType) ? FlowNames.NormalShoppingPurchaseJourney : FlowNames.PaymentProcessingFraudCheck);

        var payload = DispatcherSupport.Deserialize<PaymentEventPayload>(body);
        logger.LogInformation("Stage {Stage}: {EventType} consumed by notification-service for order {OrderId}", "NotificationTriggerConsumed", eventType, payload.OrderId);

        var resolver = sp.GetRequiredService<IUserIdResolutionService>();
        var userId = await resolver.ResolveUserIdByOrderIdAsync(payload.OrderId, cancellationToken);
        if (userId is null)
        {
            logger.LogInformation("Stage {Stage}: userId not yet resolvable for order {OrderId}, requeuing {EventType} for retry", "UserIdResolutionPendingRetryScheduled", payload.OrderId, eventType);
            return NotificationDispatchOutcome.RetryTransient;
        }

        var sender = sp.GetRequiredService<ISender>();
        logger.LogInformation("Stage {Stage}: dispatching ProcessNotificationTriggerCommand for eventId {EventId} user {UserId}", "ProcessNotificationTriggerCommandDispatched", payload.EventId, userId.Value);
        var result = await sender.Send(new ProcessNotificationTriggerCommand(payload.EventId, userId.Value, eventType, retryCount), cancellationToken);
        return result.ToOutcome();
    }
}
