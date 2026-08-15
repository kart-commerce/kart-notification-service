using Kart.Notification.Application.Common;
using Kart.Notification.Application.Features.ProcessNotificationTrigger;
using Kart.Notification.Domain.Catalog;
using Kart.Shared.Observability;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kart.Notification.Infrastructure.Messaging.Dispatchers;

/// <summary>
/// NOTIF-8's `UserRegistered` (Tier 2 welcome notification) plus the User Registration, Login &amp;
/// Authentication Journey's `OtpCodeRequested`/`PasswordResetRequested` — all three share
/// `notification.identity-events.queue` per the manifest's bindings, all carry `userId` directly
/// (no index lookup needed), same shape as OrderEventsDispatcher's own multi-routing-key branch.
/// </summary>
public static class IdentityEventsDispatcher
{
    public static async Task<NotificationDispatchOutcome> DispatchAsync(
        string routingKey, ReadOnlyMemory<byte> body, IServiceProvider sp, int retryCount, CancellationToken cancellationToken)
    {
        var sender = sp.GetRequiredService<ISender>();
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(IdentityEventsDispatcher));

        using var _ = KartFlowContext.Push(FlowNames.UserRegistrationLoginAuthentication);

        switch (routingKey)
        {
            case "identity.user.registered":
            {
                var payload = DispatcherSupport.Deserialize<UserRegisteredPayload>(body);
                logger.LogInformation("Stage {Stage}: UserRegistered consumed by notification-service for user {UserId}", "NotificationTriggerConsumed", payload.UserId);
                logger.LogInformation("Stage {Stage}: dispatching ProcessNotificationTriggerCommand for eventId {EventId} user {UserId}", "ProcessNotificationTriggerCommandDispatched", payload.EventId, payload.UserId);
                var result = await sender.Send(
                    new ProcessNotificationTriggerCommand(payload.EventId, payload.UserId, TriggeringEventType.UserRegistered, retryCount), cancellationToken);
                return result.ToOutcome();
            }

            case "identity.otp.code-requested":
            {
                var payload = DispatcherSupport.Deserialize<OtpCodeRequestedPayload>(body);
                logger.LogInformation("Stage {Stage}: OtpCodeRequested consumed by notification-service for user {UserId}", "NotificationTriggerConsumed", payload.UserId);
                var secureContent = new Dictionary<string, string> { ["code"] = payload.Code };
                logger.LogInformation("Stage {Stage}: dispatching ProcessNotificationTriggerCommand for eventId {EventId} user {UserId}", "ProcessNotificationTriggerCommandDispatched", payload.EventId, payload.UserId);
                var result = await sender.Send(
                    new ProcessNotificationTriggerCommand(payload.EventId, payload.UserId, TriggeringEventType.OtpCodeRequested, retryCount, secureContent), cancellationToken);
                return result.ToOutcome();
            }

            case "identity.password-reset.requested":
            {
                var payload = DispatcherSupport.Deserialize<PasswordResetRequestedPayload>(body);
                logger.LogInformation("Stage {Stage}: PasswordResetRequested consumed by notification-service for user {UserId}", "NotificationTriggerConsumed", payload.UserId);
                var secureContent = new Dictionary<string, string> { ["resetLink"] = payload.ResetLink };
                logger.LogInformation("Stage {Stage}: dispatching ProcessNotificationTriggerCommand for eventId {EventId} user {UserId}", "ProcessNotificationTriggerCommandDispatched", payload.EventId, payload.UserId);
                var result = await sender.Send(
                    new ProcessNotificationTriggerCommand(payload.EventId, payload.UserId, TriggeringEventType.PasswordResetRequested, retryCount, secureContent), cancellationToken);
                return result.ToOutcome();
            }

            default:
                logger.LogWarning("Stage {Stage}: unrecognized routing key {RoutingKey} on notification.identity-events.queue", "UnrecognizedRoutingKeyRejected", routingKey);
                throw new InvalidOperationException($"Unrecognized routing key '{routingKey}' on notification.identity-events.queue.");
        }
    }
}
