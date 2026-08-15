using Kart.Notification.Application.Common.Interfaces;
using Kart.Notification.Domain;
using Kart.Notification.Domain.Catalog;
using Kart.Notification.Domain.Enums;
using Kart.Shared.Auditing;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Kart.Notification.Application.Features.ProcessNotificationTrigger;

public sealed class ProcessNotificationTriggerCommandHandler(
    INotificationAttemptStore attemptStore,
    INotificationPreferenceStore preferenceStore,
    IChannelDeliveryAdapterFactory adapterFactory,
    INotificationSentPublisher publisher,
    IAuditLogWriter auditLogWriter,
    ILogger<ProcessNotificationTriggerCommandHandler> logger)
    : IRequestHandler<ProcessNotificationTriggerCommand, ProcessNotificationTriggerResult>
{
    public async Task<ProcessNotificationTriggerResult> Handle(ProcessNotificationTriggerCommand request, CancellationToken cancellationToken)
    {
        var definition = TriggeringEventCatalog.Get(request.TriggeringEventType);

        var appInstalled = await preferenceStore.GetAppInstalledAsync(request.UserId, cancellationToken);
        var channels = definition.CandidateChannelsExcludingPush().ToList();
        if (appInstalled)
        {
            channels.Add(Channel.Push);
        }

        // Checkpoint-logging taxonomy stage 5 (DecisionBranch): which channels this triggering
        // event is a candidate for - the "Select Channel" step of business-flows.md flow #10.
        logger.LogInformation(
            "Stage {Stage}: channels {Channels} selected for eventId {EventId} triggeringEventType {TriggeringEventType}",
            "ChannelsSelected", channels, request.EventId, request.TriggeringEventType);

        var needsRetry = false;
        var anyExhausted = false;

        foreach (var channel in channels)
        {
            var outcome = await attemptStore.TryCreateAsync(
                request.EventId, channel, request.UserId, request.TriggeringEventType, definition.Tier, definition.Category, cancellationToken);

            if (outcome is null)
            {
                // Redelivery of an already-handled (eventId, channel) - full no-op (ddd-model.md's
                // uniqueness invariant). Not counted as needing retry or as exhausted.
                logger.LogInformation(
                    "Stage {Stage}: notification attempt already recorded for eventId {EventId} channel {Channel}, redelivery no-op",
                    "NotificationRedeliveryNoOp", request.EventId, channel);
                continue;
            }

            // Stage 6/7 (EntityPersisted): the INSERT ... ON CONFLICT DO NOTHING RETURNING above is
            // this row's one persist point - `outcome` non-null means it was just inserted.
            logger.LogInformation(
                "Stage {Stage}: notification attempt persisted for eventId {EventId} channel {Channel} status {Outcome}",
                "NotificationAttemptPersisted", request.EventId, channel, outcome);

            if (outcome == DeliveryOutcome.Suppressed)
            {
                logger.LogInformation(
                    "Stage {Stage}: notification suppressed for eventId {EventId} channel {Channel} (recipient opted out)",
                    "NotificationSuppressed", request.EventId, channel);
                await publisher.PublishAsync(request.UserId, channel, DeliveryOutcome.Suppressed, cancellationToken);
                await WriteAuditAsync(request, channel, "notification.suppressed", cancellationToken);
                continue;
            }

            // outcome == Pending: attempt physical delivery.
            var adapter = adapterFactory.Resolve(channel);
            var deliveryContext = new NotificationDeliveryContext(request.EventId, request.UserId, request.TriggeringEventType, definition.Category, request.SecureContent);
            var deliveryResult = await adapter.SendAsync(deliveryContext, cancellationToken);

            if (deliveryResult.Status == ChannelDeliveryStatus.Sent)
            {
                await attemptStore.MarkSentAsync(request.EventId, channel, cancellationToken);
                logger.LogInformation(
                    "Stage {Stage}: notification delivered for eventId {EventId} channel {Channel}",
                    "NotificationDeliverySucceeded", request.EventId, channel);
                await publisher.PublishAsync(request.UserId, channel, DeliveryOutcome.Sent, cancellationToken);
                await WriteAuditAsync(request, channel, "notification.sent", cancellationToken);
                continue;
            }

            var newAttemptCount = await attemptStore.IncrementAttemptAsync(request.EventId, channel, cancellationToken);
            var budgetExhausted = newAttemptCount >= definition.Tier.MaxAttempts();

            if (budgetExhausted)
            {
                await attemptStore.MarkFailedAsync(request.EventId, channel, cancellationToken);
                await publisher.PublishAsync(request.UserId, channel, DeliveryOutcome.Failed, cancellationToken);
                await WriteAuditAsync(request, channel, "notification.failed", cancellationToken);
                anyExhausted = true;

                logger.LogWarning(
                    "Stage {Stage}: notification permanently failed for eventId {EventId} channel {Channel} after {AttemptCount} attempts, reason={Reason}",
                    "NotificationDeliveryPermanentlyFailed", request.EventId, channel, newAttemptCount, deliveryResult.FailureReason);

                if (definition.Tier.IsPaged())
                {
                    logger.LogCritical(
                        "Tier 1 notification permanently failed after exhausting its retry budget: eventId={EventId}, channel={Channel}, triggeringEventType={TriggeringEventType}. Requires on-call attention.",
                        request.EventId, channel, request.TriggeringEventType);
                }
            }
            else
            {
                needsRetry = true;
                logger.LogWarning(
                    "Stage {Stage}: notification delivery attempt {AttemptCount}/{MaxAttempts} failed, retry scheduled: eventId={EventId}, channel={Channel}, reason={Reason}",
                    "NotificationDeliveryRetryScheduled", newAttemptCount, definition.Tier.MaxAttempts(), request.EventId, channel, deliveryResult.FailureReason);
            }
        }

        // Stage 12 (FlowStepCompleted): terminal line for this service's participation in whichever
        // upstream flow triggered this event (Flow tag already ambient from the dispatcher's
        // KartFlowContext.Push).
        logger.LogInformation(
            "Stage {Stage}: notification trigger {TriggeringEventType} processing completed for eventId {EventId}, needsRetry={NeedsRetry}, anyExhausted={AnyExhausted}",
            "NotificationTriggerProcessCompleted", request.TriggeringEventType, request.EventId, needsRetry, anyExhausted);

        return new ProcessNotificationTriggerResult(needsRetry, anyExhausted);
    }

    private Task WriteAuditAsync(ProcessNotificationTriggerCommand request, Channel channel, string action, CancellationToken cancellationToken) =>
        auditLogWriter.WriteAsync(
            AuditLogEntry.Create(
                "kart-notification-service",
                SystemPrincipals.NotificationSendPipeline,
                "system",
                action,
                "NotificationAttempt",
                $"{request.EventId}:{channel}",
                new Dictionary<string, object?> { ["triggeringEventType"] = request.TriggeringEventType, ["userId"] = request.UserId }),
            cancellationToken);
}
