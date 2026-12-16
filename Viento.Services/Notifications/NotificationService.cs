using Viento.DataAccess.IRepositories.Notifications;
using Viento.Models.Common;
using Viento.Models.Notifications;
using Microsoft.Extensions.Options;
using Viento.Services.Infrastructure.Messaging;
using Viento.Services.People;

namespace Viento.Services.Notifications;

/// <summary>The signed-in user's bell, and their notification preferences.</summary>
public interface INotificationService
{
    Task<NotificationListResponse> ListAsync(long userId, NotificationListQuery query, CancellationToken cancellationToken = default);
    Task<UnreadCountResponse> GetUnreadCountAsync(long userId, CancellationToken cancellationToken = default);
    Task<UnreadCountResponse> MarkReadAsync(long userId, long? id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PreferenceResponse>> GetPreferencesAsync(long userId, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<PreferenceResponse>>> SavePreferencesAsync(long userId, SavePreferencesRequest request, CancellationToken cancellationToken = default);
}

internal sealed class NotificationService(INotificationRepository repository) : INotificationService
{
    public async Task<NotificationListResponse> ListAsync(long userId, NotificationListQuery query, CancellationToken cancellationToken = default)
    {
        var category = NotificationCategories.IsValid(query.Category) ? query.Category : null;
        var (page, unread) = await repository.ListNotificationsAsync(userId, query.UnreadOnly, category, query, cancellationToken);
        return new NotificationListResponse
        {
            Items = page.Items.Select(n => new NotificationResponse
            {
                Id = n.Id,
                Type = n.TemplateCode,
                Category = n.Category,
                Title = n.Title,
                Body = n.Body,
                Link = n.Link,
                IsRead = n.ReadAt is not null,
                CreatedAt = n.CreatedAt,
            }).ToList(),
            PageNumber = page.PageNumber,
            PageSize = page.PageSize,
            TotalCount = page.TotalCount,
            TotalPages = page.TotalPages,
            HasNextPage = page.HasNextPage,
            UnreadCount = unread,
        };
    }

    public async Task<UnreadCountResponse> GetUnreadCountAsync(long userId, CancellationToken cancellationToken = default)
    {
        var r = await repository.GetUnreadCountAsync(userId, cancellationToken);
        return new UnreadCountResponse(r.UnreadCount, r.LatestId);
    }

    public async Task<UnreadCountResponse> MarkReadAsync(long userId, long? id, CancellationToken cancellationToken = default)
    {
        await repository.MarkReadAsync(userId, id, cancellationToken);
        return await GetUnreadCountAsync(userId, cancellationToken);
    }

    public async Task<IReadOnlyList<PreferenceResponse>> GetPreferencesAsync(long userId, CancellationToken cancellationToken = default)
    {
        var saved = await repository.ListPreferencesAsync(userId, cancellationToken);
        return NotificationCategories.All.Select(c =>
        {
            var p = saved.FirstOrDefault(s => s.Category == c.Code);
            return new PreferenceResponse
            {
                Category = c.Code,
                Label = c.Label,
                Description = c.Description,
                Sms = p?.SmsEnabled ?? true,
                Email = p?.EmailEnabled ?? true,
                WhatsApp = p?.WhatsAppEnabled ?? true,
            };
        }).ToList();
    }

    public async Task<Result<IReadOnlyList<PreferenceResponse>>> SavePreferencesAsync(long userId, SavePreferencesRequest request,
        CancellationToken cancellationToken = default)
    {
        var invalid = request.Items.FirstOrDefault(i => !NotificationCategories.IsValid(i.Category));
        if (invalid is not null)
            return Error.Validation("Notifications.InvalidCategory", $"Unknown notification category '{invalid.Category}'.");

        foreach (var item in request.Items.DistinctBy(i => i.Category))
            await repository.SavePreferenceAsync(userId, item.Category, item.Sms, item.Email, item.WhatsApp, cancellationToken);

        return Result.Success(await GetPreferencesAsync(userId, cancellationToken));
    }
}

/// <summary>Admin: notification templates (text, DLT ids, on/off) and the SMS / email / WhatsApp delivery log.</summary>
public interface INotificationAdminService
{
    Task<IReadOnlyList<TemplateResponse>> ListTemplatesAsync(TemplateListQuery query, CancellationToken cancellationToken = default);
    Task<Result<TemplateResponse>> UpdateTemplateAsync(long adminId, int id, UpdateTemplateRequest request, CancellationToken cancellationToken = default);
    PreviewTemplateResponse Preview(PreviewTemplateRequest request);
    Task<PagedResult<DeliveryLogRecord>> ListDeliveriesAsync(DeliveryLogQuery query, CancellationToken cancellationToken = default);
}

internal sealed class NotificationAdminService(INotificationRepository repository, INotificationTemplateCache cache,
    IOptionsMonitor<WhatsAppOptions> whatsApp) : INotificationAdminService
{
    public async Task<IReadOnlyList<TemplateResponse>> ListTemplatesAsync(TemplateListQuery query, CancellationToken cancellationToken = default) =>
        (await repository.ListTemplatesAsync(query, cancellationToken)).Select(Map).ToList();

    public async Task<Result<TemplateResponse>> UpdateTemplateAsync(long adminId, int id, UpdateTemplateRequest request,
        CancellationToken cancellationToken = default)
    {
        var rowVer = RowVersion.Decode(request.RowVersion);
        if (rowVer is null) return Error.Validation("Notifications.RowVersionRequired", "Reload the template and try again.");

        var saved = await repository.UpdateTemplateAsync(id, request.Subject?.Trim(), request.Body.Trim(), request.DltTemplateId?.Trim(),
            request.IsActive, rowVer, adminId, cancellationToken);
        cache.Invalidate();
        return Map(saved);
    }

    public PreviewTemplateResponse Preview(PreviewTemplateRequest request)
    {
        var data = new Dictionary<string, string?>(request.Data ?? [], StringComparer.OrdinalIgnoreCase);
        var used = TemplateText.Placeholders(request.Subject, request.Body);
        var missing = used.Where(p => !data.ContainsKey(p)).ToList();
        foreach (var p in missing) data[p] = $"[{p}]";
        return new PreviewTemplateResponse(
            request.Subject is null ? null : TemplateText.Render(request.Subject, data),
            TemplateText.Render(request.Body, data),
            missing);
    }

    public Task<PagedResult<DeliveryLogRecord>> ListDeliveriesAsync(DeliveryLogQuery query, CancellationToken cancellationToken = default) =>
        repository.ListDeliveriesAsync(query, cancellationToken);

    private TemplateResponse Map(TemplateRecord t) => new()
    {
        Id = t.Id,
        Code = t.Code,
        Channel = t.Channel,
        Audience = t.Audience,
        Category = t.Category,
        IsTransactional = t.IsTransactional,
        Name = t.Name,
        Subject = t.Subject,
        Body = t.Body,
        DltTemplateId = t.DltTemplateId,
        IsActive = t.IsActive,
        WhatsApp = t.Channel == NotificationChannel.WhatsApp ? WhatsAppInfo(t.Code) : null,
        Placeholders = TemplateText.Placeholders(t.Subject, t.Body),
        UpdatedAt = t.UpdatedAt,
        RowVersion = RowVersion.Encode(t.RowVer),
    };

    private WhatsAppTemplateInfo? WhatsAppInfo(string code)
    {
        var meta = whatsApp.CurrentValue.Meta;
        var t = meta.FindNotificationTemplate(code);
        return t is null
            ? null
            : new WhatsAppTemplateInfo(t.Name.Trim(), string.IsNullOrWhiteSpace(t.Language) ? meta.TemplateLanguage : t.Language.Trim(),
                t.BodyParameters, string.IsNullOrWhiteSpace(t.ButtonUrlParameter) ? null : t.ButtonUrlParameter);
    }
}
