using Microsoft.Extensions.Logging;
using Viento.DataAccess.Context;
using Viento.DataAccess.IRepositories;
using Viento.DataAccess.IRepositories.Support;
using Viento.Models.Common;
using Viento.Models.Identity;
using Viento.Models.Support;
using Viento.Services.Identity;
using Viento.Services.Notifications;

namespace Viento.Services.Support;

/// <summary>The storefront "Contact us" form: saved, emailed to the admin inbox and shown in the admins' bell.</summary>
public interface IContactService
{
    Task<Result<MessageResponse>> SubmitAsync(ContactMessageRequest request, long? userId, ClientContext client,
        CancellationToken cancellationToken = default);

    Task<ContactMessageListResponse> ListAsync(ContactMessageListQuery query, CancellationToken cancellationToken = default);

    Task SetStatusAsync(long id, ContactMessageStatus status, long adminUserId, CancellationToken cancellationToken = default);
}


internal sealed class ContactService(
    IContactMessageRepository messages,
    IOutboxRepository outbox,
    IUnitOfWork unitOfWork,
    IOtpService otp,
    ILogger<ContactService> logger) : IContactService
{
    private const string Thanks = "Thank you for writing to us. Our team will reply to your email within one business day.";

    public async Task<Result<MessageResponse>> SubmitAsync(ContactMessageRequest request, long? userId, ClientContext client,
        CancellationToken cancellationToken = default)
    {
        // Bots fill every field; people never see this one. Pretend it worked so the bot learns nothing.
        if (!string.IsNullOrWhiteSpace(request.Website)) return new MessageResponse(Thanks);

        var name = Clean(request.Name, 150);
        var email = request.Email.Trim().ToLowerInvariant();
        var message = Clean(request.Message, 4000);
        var subject = Clean(request.Subject, 200);
        if (subject.Length == 0) subject = "Message from the website";
        var phone = string.IsNullOrWhiteSpace(request.Phone) ? null : Clean(request.Phone, 20);
        if (name.Length < 2) return Error.Validation("Support.NameRequired", "Enter your name.");
        if (message.Length < 10) return Error.Validation("Support.MessageRequired", "Write a message of at least 10 characters.");

        long id;
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            id = await messages.CreateAsync(new ContactMessageWrite(name, email, phone, subject, message, userId, otp.HashIp(client.IpAddress)),
                cancellationToken);
            await outbox.EnqueueAdminAlertAsync(TemplateCodes.AdminContactNew, "/admin/contact-messages", cancellationToken,
                ("senderName", name), ("senderEmail", email), ("senderPhone", phone ?? "-"), ("subject", subject), ("message", message));
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }

        logger.LogInformation("Contact message {Id} received{User}.", id, userId is null ? string.Empty : $" from user {userId}");
        return new MessageResponse(Thanks);
    }

    public Task<ContactMessageListResponse> ListAsync(ContactMessageListQuery query, CancellationToken cancellationToken = default) =>
        messages.ListAsync(query, cancellationToken);

    public Task SetStatusAsync(long id, ContactMessageStatus status, long adminUserId, CancellationToken cancellationToken = default) =>
        messages.SetStatusAsync(id, status, adminUserId, cancellationToken);

    private static string Clean(string? value, int max)
    {
        var text = (value ?? string.Empty).Trim();
        return text.Length <= max ? text : text[..max];
    }
}
