using Dapper;
using Viento.DataAccess.Execution;
using Viento.DataAccess.IRepositories.Notifications;
using Viento.Models.Common;
using Viento.Models.Notifications;

namespace Viento.DataAccess.Repositories.Notifications;

internal sealed class NotificationRepository(IStoredProcedureExecutor sp) : INotificationRepository
{
    public Task<IReadOnlyList<TemplateRecord>> ListActiveTemplatesAsync(CancellationToken cancellationToken = default) =>
        sp.QueryAsync<TemplateRecord>("[notifications].[usp_Template_ListActive]", null, cancellationToken);

    public Task<IReadOnlyList<TemplateRecord>> ListTemplatesAsync(TemplateListQuery query, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<TemplateRecord>("[notifications].[usp_Template_List]", new
        {
            Channel = (byte?)query.Channel,
            Audience = (byte?)query.Audience,
            Category = string.IsNullOrWhiteSpace(query.Category) ? null : query.Category.Trim(),
            Search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim(),
        }, cancellationToken);

    public async Task<TemplateRecord> UpdateTemplateAsync(int id, string? subject, string body, string? dltTemplateId, bool isActive, byte[] rowVer,
        long userId, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<TemplateRecord>("[notifications].[usp_Template_Update]", new
        {
            Id = id,
            Subject = subject,
            Body = body,
            DltTemplateId = dltTemplateId,
            IsActive = isActive,
            RowVer = rowVer,
            UserId = userId,
        }, cancellationToken))!;

    public Task<long?> CreateNotificationAsync(long userId, string templateCode, string category, string title, string body, string? link,
        string? dedupKey, CancellationToken cancellationToken = default) =>
        sp.ExecuteScalarAsync<long?>("[notifications].[usp_Notification_Create]", new
        {
            UserId = userId,
            TemplateCode = templateCode,
            Category = category,
            Title = title,
            Body = body,
            Link = link,
            DedupKey = dedupKey,
        }, cancellationToken);

    public Task<(PagedResult<NotificationRecord> Page, int UnreadCount)> ListNotificationsAsync(long userId, bool unreadOnly, string? category,
        PagedRequest paging, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[notifications].[usp_Notification_List]", new
        {
            UserId = userId,
            UnreadOnly = unreadOnly,
            Category = category,
            paging.PageNumber,
            paging.PageSize,
            paging.SortBy,
            paging.SortDir,
        }, async grid =>
        {
            var rows = (await grid.ReadAsync<NotificationRecord>()).AsList();
            var total = await grid.ReadSingleAsync<int>();
            var unread = await grid.ReadSingleAsync<int>();
            return (new PagedResult<NotificationRecord>(rows, total, paging.PageNumber, paging.PageSize), unread);
        }, cancellationToken);

    public async Task<UnreadCountRecord> GetUnreadCountAsync(long userId, CancellationToken cancellationToken = default) =>
        await sp.QuerySingleOrDefaultAsync<UnreadCountRecord>("[notifications].[usp_Notification_UnreadCount]", new { UserId = userId },
            cancellationToken) ?? new UnreadCountRecord();

    public async Task<int> MarkReadAsync(long userId, long? id, CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<int>("[notifications].[usp_Notification_MarkRead]", new { UserId = userId, Id = id }, cancellationToken);

    public async Task<DeliveryLogBeginResult> BeginDeliveryAsync(DeliveryLogWrite v, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<DeliveryLogBeginResult>("[notifications].[usp_DeliveryLog_Begin]", new
        {
            Channel = (byte)v.Channel,
            v.UserId,
            v.TemplateCode,
            v.Recipient,
            v.Subject,
            v.Body,
            v.DltTemplateId,
            v.DedupKey,
            Status = (byte)v.Status,
            v.MetaTemplateName,
        }, cancellationToken))!;

    public Task CompleteDeliveryAsync(NotificationChannel channel, long logId, DeliveryStatus status, string? error,
        CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[notifications].[usp_DeliveryLog_Complete]", new
        {
            Channel = (byte)channel,
            LogId = logId,
            Status = (byte)status,
            Error = error is { Length: > 500 } ? error[..500] : error,
        }, cancellationToken);

    public Task<PagedResult<DeliveryLogRecord>> ListDeliveriesAsync(DeliveryLogQuery q, CancellationToken cancellationToken = default) =>
        sp.QueryPagedAsync<DeliveryLogRecord>("[notifications].[usp_DeliveryLog_List]", new
        {
            Channel = (byte)q.Channel,
            Status = (byte?)q.Status,
            TemplateCode = string.IsNullOrWhiteSpace(q.TemplateCode) ? null : q.TemplateCode.Trim(),
            q.UserId,
            Search = string.IsNullOrWhiteSpace(q.Search) ? null : q.Search.Trim(),
            q.From,
            q.To,
            q.PageNumber,
            q.PageSize,
            q.SortBy,
            q.SortDir,
        }, q, cancellationToken);

    public Task<IReadOnlyList<PreferenceRecord>> ListPreferencesAsync(long userId, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<PreferenceRecord>("[notifications].[usp_Preference_List]", new { UserId = userId }, cancellationToken);

    public Task SavePreferenceAsync(long userId, string category, bool sms, bool email, bool? whatsApp,
        CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[notifications].[usp_Preference_Save]",
            new { UserId = userId, Category = category, SmsEnabled = sms, EmailEnabled = email, WhatsAppEnabled = whatsApp }, cancellationToken);
}
