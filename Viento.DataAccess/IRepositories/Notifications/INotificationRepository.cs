using Viento.Models.Common;
using Viento.Models.Notifications;

namespace Viento.DataAccess.IRepositories.Notifications;

/// <summary>notifications schema: templates, in-app notifications, delivery logs and user preferences.</summary>
public interface INotificationRepository
{
    Task<IReadOnlyList<TemplateRecord>> ListActiveTemplatesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TemplateRecord>> ListTemplatesAsync(TemplateListQuery query, CancellationToken cancellationToken = default);

    Task<TemplateRecord> UpdateTemplateAsync(int id, string? subject, string body, string? dltTemplateId, bool isActive, byte[] rowVer,
        long userId, CancellationToken cancellationToken = default);

    /// <summary>Returns the new id, or null when a notification with the same dedup key already exists.</summary>
    Task<long?> CreateNotificationAsync(long userId, string templateCode, string category, string title, string body, string? link,
        string? dedupKey, CancellationToken cancellationToken = default);

    Task<(PagedResult<NotificationRecord> Page, int UnreadCount)> ListNotificationsAsync(long userId, bool unreadOnly, string? category,
        PagedRequest paging, CancellationToken cancellationToken = default);

    Task<UnreadCountRecord> GetUnreadCountAsync(long userId, CancellationToken cancellationToken = default);

    /// <summary>Marks one (<paramref name="id"/>) or all notifications read; returns the remaining unread count.</summary>
    Task<int> MarkReadAsync(long userId, long? id, CancellationToken cancellationToken = default);

    Task<DeliveryLogBeginResult> BeginDeliveryAsync(DeliveryLogWrite values, CancellationToken cancellationToken = default);

    Task CompleteDeliveryAsync(NotificationChannel channel, long logId, DeliveryStatus status, string? error,
        CancellationToken cancellationToken = default);

    Task<PagedResult<DeliveryLogRecord>> ListDeliveriesAsync(DeliveryLogQuery query, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PreferenceRecord>> ListPreferencesAsync(long userId, CancellationToken cancellationToken = default);

    /// <param name="whatsApp">Null keeps the saved WhatsApp switch (on for a new row).</param>
    Task SavePreferenceAsync(long userId, string category, bool sms, bool email, bool? whatsApp, CancellationToken cancellationToken = default);
}
