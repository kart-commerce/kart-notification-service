using Kart.Notification.Application.Common.Interfaces;
using Kart.Notification.Domain;
using Kart.Shared.Auditing;
using MediatR;
using Microsoft.Extensions.Logging;

namespace Kart.Notification.Application.Features.UpsertNotificationPreference;

public sealed class UpsertNotificationPreferenceCommandHandler(
    INotificationPreferenceStore preferenceStore,
    IAuditLogWriter auditLogWriter,
    ILogger<UpsertNotificationPreferenceCommandHandler> logger)
    : IRequestHandler<UpsertNotificationPreferenceCommand>
{
    public async Task Handle(UpsertNotificationPreferenceCommand request, CancellationToken cancellationToken)
    {
        await preferenceStore.UpsertAsync(request.UserId, request.OptOutMatrixJson, request.AppInstalled, cancellationToken);

        logger.LogInformation(
            "Stage {Stage}: notification preference persisted for user {UserId}",
            "NotificationPreferencePersisted", request.UserId);

        await auditLogWriter.WriteAsync(
            AuditLogEntry.Create(
                "kart-notification-service",
                SystemPrincipals.PreferenceSyncConsumer,
                "system",
                "notification-preference.updated",
                "NotificationPreference",
                request.UserId.ToString()),
            cancellationToken);

        logger.LogInformation(
            "Stage {Stage}: user {UserId} notification preference sync completed",
            "NotificationPreferenceSyncCompleted", request.UserId);
    }
}
