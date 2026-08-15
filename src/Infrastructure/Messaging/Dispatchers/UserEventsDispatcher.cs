using System.Text.Json;
using Kart.Notification.Application.Features.UpsertNotificationPreference;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kart.Notification.Infrastructure.Messaging.Dispatchers;

/// <summary>
/// NOTIF-9's `UserNotificationPreferenceUpdated` leg - a full-map-replace upsert, naturally idempotent under redelivery, so this always acks (no per-attempt retry ceiling to track, unlike `NotificationAttempt`).
/// Deliberately no <c>KartFlowContext.Push</c> here: this event is a profile/preference sync, not
/// part of any of business-flows.md's 18 named flows - left unmapped rather than guessed, same as
/// kart-admin-service's own `user.lock`/`user.unlock` precedent (checkpoint-logging-standard.md).
/// </summary>
public static class UserEventsDispatcher
{
    public static async Task<NotificationDispatchOutcome> DispatchAsync(
        string routingKey, ReadOnlyMemory<byte> body, IServiceProvider sp, int retryCount, CancellationToken cancellationToken)
    {
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(UserEventsDispatcher));
        var payload = DispatcherSupport.Deserialize<UserNotificationPreferenceUpdatedPayload>(body);
        logger.LogInformation("Stage {Stage}: UserNotificationPreferenceUpdated consumed by notification-service for user {UserId}", "UserNotificationPreferenceUpdatedConsumed", payload.UserId);

        var optOutMatrixJson = JsonSerializer.Serialize(payload.OptOutMatrix, DispatcherSupport.SerializerOptions);

        var sender = sp.GetRequiredService<ISender>();
        logger.LogInformation("Stage {Stage}: dispatching UpsertNotificationPreferenceCommand for user {UserId}", "UpsertNotificationPreferenceCommandDispatched", payload.UserId);
        await sender.Send(new UpsertNotificationPreferenceCommand(payload.UserId, optOutMatrixJson, payload.AppInstalled), cancellationToken);

        return NotificationDispatchOutcome.Ack;
    }
}
