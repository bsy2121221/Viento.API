using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Common;
using Viento.Models.Notifications;
using Viento.Services.Notifications;

namespace Viento.API.Controllers.V1;

/// <summary>The bell: in-app notifications of the signed-in user (customer, seller or admin), and notification preferences.</summary>
[Route(ApiRoutes.V1 + "/me/notifications")]
[Authorize]
public sealed class MeNotificationsController(ICurrentUser currentUser, INotificationService notifications) : ApiControllerBase
{
    /// <summary>Newest first. Filters: unreadOnly, category (orders, returns, reviews, support, account, offers). Includes unreadCount.</summary>
    [HttpGet]
    [ProducesResponseType<NotificationListResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] NotificationListQuery query, CancellationToken cancellationToken) =>
        Ok(await notifications.ListAsync(currentUser.RequiredUserId, query, cancellationToken));

    /// <summary>Badge count. Poll this (it is cheap); latestId changes when something new arrives.</summary>
    [HttpGet("unread-count")]
    [ProducesResponseType<UnreadCountResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UnreadCount(CancellationToken cancellationToken) =>
        Ok(await notifications.GetUnreadCountAsync(currentUser.RequiredUserId, cancellationToken));

    [HttpPost("{id:long}/read")]
    [ProducesResponseType<UnreadCountResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> MarkRead(long id, CancellationToken cancellationToken) =>
        Ok(await notifications.MarkReadAsync(currentUser.RequiredUserId, id, cancellationToken));

    [HttpPost("read-all")]
    [ProducesResponseType<UnreadCountResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> MarkAllRead(CancellationToken cancellationToken) =>
        Ok(await notifications.MarkReadAsync(currentUser.RequiredUserId, null, cancellationToken));

    /// <summary>SMS, email and WhatsApp switches per category. In-app is always on; essential messages (order placed, refunds, account status) are always sent.</summary>
    [HttpGet("preferences")]
    [ProducesResponseType<IReadOnlyList<PreferenceResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPreferences(CancellationToken cancellationToken) =>
        Ok(await notifications.GetPreferencesAsync(currentUser.RequiredUserId, cancellationToken));

    /// <summary>Example: { "items": [ { "category": "offers", "sms": false, "email": true, "whatsApp": false } ] }. Omitting whatsApp keeps the saved value.</summary>
    [HttpPut("preferences")]
    [ProducesResponseType<IReadOnlyList<PreferenceResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SavePreferences([FromBody] SavePreferencesRequest request, CancellationToken cancellationToken) =>
        FromResult(await notifications.SavePreferencesAsync(currentUser.RequiredUserId, request, cancellationToken));
}

/// <summary>Notification templates and delivery logs. Needs content.manage.</summary>
[Route(ApiRoutes.V1 + "/admin/notifications")]
[Authorize(Policy = Policies.ContentManage)]
public sealed class AdminNotificationsController(ICurrentUser currentUser, INotificationAdminService admin) : ApiControllerBase
{
    /// <summary>Filters: channel (sms, email, inApp, whatsApp), audience (buyer, seller, admin), category, search.</summary>
    [HttpGet("templates")]
    [ProducesResponseType<IReadOnlyList<TemplateResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ListTemplates([FromQuery] TemplateListQuery query, CancellationToken cancellationToken) =>
        Ok(await admin.ListTemplatesAsync(query, cancellationToken));

    /// <summary>Changes the text, DLT template id or on/off switch. Send rowVersion from the list. SMS text must match the DLT-approved template; WhatsApp text is a preview only (the Meta template and its variables are set in appsettings WhatsApp:Meta:NotificationTemplates).</summary>
    [HttpPut("templates/{id:int}")]
    [ProducesResponseType<TemplateResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateTemplate(int id, [FromBody] UpdateTemplateRequest request, CancellationToken cancellationToken) =>
        FromResult(await admin.UpdateTemplateAsync(currentUser.RequiredUserId, id, request, cancellationToken));

    /// <summary>Renders a subject/body with sample data; missing placeholders are shown as [name].</summary>
    [HttpPost("templates/preview")]
    [ProducesResponseType<PreviewTemplateResponse>(StatusCodes.Status200OK)]
    public IActionResult Preview([FromBody] PreviewTemplateRequest request) => Ok(admin.Preview(request));

    /// <summary>SMS (channel=sms), email (channel=email) or WhatsApp (channel=whatsApp) delivery log. Recipients are masked.</summary>
    [HttpGet("logs")]
    [ProducesResponseType<PagedResult<DeliveryLogRecord>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Logs([FromQuery] DeliveryLogQuery query, CancellationToken cancellationToken) =>
        Ok(await admin.ListDeliveriesAsync(query, cancellationToken));
}
