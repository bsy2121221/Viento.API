using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Identity;
using Viento.Models.Support;
using Viento.Services.Identity;
using Viento.Services.Support;

namespace Viento.API.Controllers.V1.Support;

/// <summary>The storefront "Contact us" form. Open to everyone; the message is emailed to the admin inbox and shown in the admins' bell.</summary>
[Route(ApiRoutes.V1 + "/contact")]
[AllowAnonymous]
public sealed class ContactController(IContactService contact, ICurrentUser currentUser) : ApiControllerBase
{
    /// <summary>Sends a message to the VIENTO team. Leave "website" empty (it is a spam trap).</summary>
    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.Otp)]
    [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Send([FromBody] ContactMessageRequest request, CancellationToken cancellationToken) =>
        FromResult(await contact.SubmitAsync(request, currentUser.UserId,
            new ClientContext(HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString()), cancellationToken));
}

/// <summary>Contact us messages for the support team (support.manage).</summary>
[Route(ApiRoutes.V1 + "/admin/contact-messages")]
[Authorize(Policy = Policies.SupportManage)]
public sealed class AdminContactMessagesController(IContactService contact, ICurrentUser currentUser) : ApiControllerBase
{
    /// <summary>Newest first. status: new or handled (empty = all). search: name, email, phone or subject. Includes newCount.</summary>
    [HttpGet]
    [ProducesResponseType<ContactMessageListResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] ContactMessageListQuery query, CancellationToken cancellationToken) =>
        Ok(await contact.ListAsync(query, cancellationToken));

    /// <summary>Marks a message handled (or back to new): { "status": "handled" }.</summary>
    [HttpPut("{id:long}/status")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> SetStatus(long id, [FromBody] SetContactMessageStatusRequest request, CancellationToken cancellationToken)
    {
        await contact.SetStatusAsync(id, request.Status, currentUser.RequiredUserId, cancellationToken);
        return NoContent();
    }
}
