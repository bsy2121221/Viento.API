using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.DataAccess.Context;
using Viento.DataAccess.IRepositories;
using Viento.DataAccess.IRepositories.Catalog;
using Viento.DataAccess.IRepositories.Identity;
using Viento.DataAccess.IRepositories.People;
using Viento.DataAccess.IRepositories.Reviews;
using Viento.DataAccess.IRepositories.Sellers;
using Viento.Models.Common;
using Viento.Models.Reviews;
using Viento.Models.Sellers;
using Viento.Services.Infrastructure.Storage;
using Viento.Services.Notifications;
using Viento.Services.People;
using Viento.Services.Sellers;

namespace Viento.Services.Reviews;

/// <summary>Bound from the "Reviews" section.</summary>
public sealed class ReviewOptions
{
    public const string SectionName = "Reviews";

    /// <summary>false (default): new and edited reviews wait for an admin. true: they are published at once.</summary>
    public bool AutoPublish { get; set; }

    public int MaxImages { get; set; } = 5;
    public long MaxImageBytes { get; set; } = 5 * 1024 * 1024;
}

/// <summary>
/// Product reviews and ratings (verified purchase only: one review per delivered order line), helpful votes, seller
/// ratings and product questions and answers. Reviews wait for admin moderation unless Reviews:AutoPublish is on.
/// Every change to the published set refreshes the product's rating in the catalogue in the same unit of work.
/// </summary>
public interface IReviewService
{
    // Public
    Task<ReviewSummaryResponse> GetSummaryAsync(long productId, CancellationToken cancellationToken = default);
    Task<PagedResult<PublicReviewResponse>> ListPublicAsync(long productId, long? viewerUserId, PublicReviewQuery query, CancellationToken cancellationToken = default);
    Task<PagedResult<QuestionResponse>> ListPublicQuestionsAsync(long productId, PagedRequest query, CancellationToken cancellationToken = default);

    // Signed-in customer
    Task<Result<ReviewPhotoUploadResponse>> UploadImageAsync(long userId, UploadedFile file, CancellationToken cancellationToken = default);
    Task<PagedResult<ReviewResponse>> ListMineAsync(long userId, ReviewListQuery query, CancellationToken cancellationToken = default);
    Task<Result<ReviewResponse>> GetMineAsync(long userId, long reviewId, CancellationToken cancellationToken = default);
    Task<PendingReviewsResponse> GetPendingAsync(long userId, CancellationToken cancellationToken = default);
    Task<Result<ReviewResponse>> CreateAsync(long userId, SaveReviewRequest request, CancellationToken cancellationToken = default);
    Task<Result<ReviewResponse>> UpdateAsync(long userId, long reviewId, SaveReviewRequest request, CancellationToken cancellationToken = default);
    Task<Result> DeleteAsync(long userId, long reviewId, CancellationToken cancellationToken = default);
    Task<Result<ReviewVoteResponse>> VoteAsync(long userId, long reviewId, bool helpful, CancellationToken cancellationToken = default);
    Task<Result<SellerRatingResponse>> RateSellerAsync(long userId, string subOrderNumber, SellerRatingRequest request, CancellationToken cancellationToken = default);
    Task<Result<QuestionResponse>> AskAsync(long userId, long productId, AskQuestionRequest request, CancellationToken cancellationToken = default);

    // Seller panel
    Task<Result<PagedResult<ReviewResponse>>> ListForSellerAsync(long userId, ReviewListQuery query, CancellationToken cancellationToken = default);
    Task<Result<PagedResult<QuestionResponse>>> ListSellerQuestionsAsync(long userId, QuestionListQuery query, CancellationToken cancellationToken = default);
    Task<Result<QuestionResponse>> AnswerAsSellerAsync(long userId, long questionId, AnswerQuestionRequest request, CancellationToken cancellationToken = default);

    // Admin
    Task<PagedResult<ReviewResponse>> ListAllAsync(ReviewListQuery query, CancellationToken cancellationToken = default);
    Task<Result<ReviewResponse>> PublishAsync(long adminId, long reviewId, CancellationToken cancellationToken = default);
    Task<Result<ReviewResponse>> RejectAsync(long adminId, long reviewId, ModerateReviewRequest request, CancellationToken cancellationToken = default);
    Task<Result<ReviewResponse>> HideAsync(long adminId, long reviewId, ModerateReviewRequest request, CancellationToken cancellationToken = default);
    Task<PagedResult<QuestionResponse>> ListAllQuestionsAsync(QuestionListQuery query, CancellationToken cancellationToken = default);
    Task<Result> SetQuestionStatusAsync(long adminId, long questionId, QuestionStatus status, CancellationToken cancellationToken = default);
    Task<Result> SetAnswerStatusAsync(long adminId, long answerId, QuestionStatus status, CancellationToken cancellationToken = default);
    Task<Result<QuestionResponse>> AnswerAsAdminAsync(long adminId, long questionId, AnswerQuestionRequest request, CancellationToken cancellationToken = default);
}

internal sealed class ReviewService(
    IReviewRepository reviews,
    IReviewOrderLookup orderLookup,
    IRatingSummaryWriter ratings,
    IProductRepository products,
    ISellerRepository sellers,
    IPublicSellerRepository sellerInfo,
    IUserRepository users,
    IPersonRepository persons,
    IFileStorage storage,
    IOutboxRepository outbox,
    IUnitOfWork unitOfWork,
    IOptions<ReviewOptions> options,
    IOptions<StorageOptions> storageOptions,
    ILogger<ReviewService> logger) : IReviewService
{
    private readonly ReviewOptions _options = options.Value;
    private readonly StorageOptions _storage = storageOptions.Value;

    private const string VientoName = "VIENTO";
    private const string FallbackName = "VIENTO customer";

    private static readonly Error NotFound = Error.NotFound("Reviews.NotFound", "Review not found.");
    private static readonly Error SellerNotApproved = Error.Forbidden("Reviews.SellerNotApproved", "Your seller account is not approved.");

    // ---------------------------------------------------------------- Public

    public async Task<ReviewSummaryResponse> GetSummaryAsync(long productId, CancellationToken cancellationToken = default)
    {
        var s = await reviews.GetSummaryAsync(productId, cancellationToken);
        return new ReviewSummaryResponse
        {
            AvgRating = s.AvgRating,
            RatingCount = s.RatingCount,
            Distribution =
            [
                new() { Stars = 5, Count = s.Stars5 },
                new() { Stars = 4, Count = s.Stars4 },
                new() { Stars = 3, Count = s.Stars3 },
                new() { Stars = 2, Count = s.Stars2 },
                new() { Stars = 1, Count = s.Stars1 },
            ],
            WithPhotosCount = s.WithPhotosCount,
            WithTextCount = s.WithTextCount,
        };
    }

    public async Task<PagedResult<PublicReviewResponse>> ListPublicAsync(long productId, long? viewerUserId, PublicReviewQuery query,
        CancellationToken cancellationToken = default)
    {
        var data = await reviews.ListPublicAsync(productId, query.Rating, query.WithPhotos, viewerUserId, query, cancellationToken);
        var images = data.Images.ToLookup(i => i.ReviewId);
        var items = data.Page.Items.Select(r => new PublicReviewResponse
        {
            Id = r.Id,
            Rating = r.Rating,
            Title = r.Title,
            Body = r.Body,
            ReviewerName = r.ReviewerName,
            VariantText = r.VariantText,
            IsVerifiedPurchase = r.IsVerifiedPurchase,
            HelpfulCount = r.HelpfulCount,
            VotedByMe = r.VotedByMe,
            IsMine = r.IsMine,
            Images = images[r.Id].Select(i => new ReviewImageResponse { Id = i.Id, Url = i.Url }).ToList(),
            PublishedAt = r.PublishedAt,
            IsEdited = r.UpdatedAt is not null,
        }).ToList();
        return new PagedResult<PublicReviewResponse>(items, data.Page.TotalCount, data.Page.PageNumber, data.Page.PageSize);
    }

    public async Task<PagedResult<QuestionResponse>> ListPublicQuestionsAsync(long productId, PagedRequest query,
        CancellationToken cancellationToken = default) =>
        MapQuestions(await reviews.ListPublicQuestionsAsync(productId, query, cancellationToken));

    // ---------------------------------------------------------------- Buyer

    public async Task<Result<ReviewPhotoUploadResponse>> UploadImageAsync(long userId, UploadedFile file, CancellationToken cancellationToken = default)
    {
        var maxMb = _options.MaxImageBytes / (1024 * 1024);
        if (file.Length <= 0) return Error.Validation("Reviews.EmptyFile", "The photo is empty.");
        if (file.Length > _options.MaxImageBytes) return Error.Validation("Reviews.FileTooLarge", $"The photo is too large. The limit is {maxMb} MB.");

        using var buffer = new MemoryStream((int)file.Length);
        await file.Content.CopyToAsync(buffer, cancellationToken);
        if (buffer.Length > _options.MaxImageBytes) return Error.Validation("Reviews.FileTooLarge", $"The photo is too large. The limit is {maxMb} MB.");
        var bytes = buffer.ToArray();
        var contentType = UploadInspector.Sniff(bytes.AsSpan(0, Math.Min(bytes.Length, 16)));
        if (contentType is not (UploadInspector.Jpeg or UploadInspector.Png or UploadInspector.Webp))
            return Error.Validation("Reviews.InvalidFileType", "Upload a JPG, PNG or WebP photo.");

        await using var stream = new MemoryStream(bytes);
        var stored = await storage.SaveAsync(stream, "photo" + UploadInspector.Extension(contentType), contentType, ImageFolder(userId),
            FileVisibility.Public, cancellationToken);
        return new ReviewPhotoUploadResponse
        {
            Key = stored.Key,
            Url = stored.PublicUrl ?? PublicUrl(stored.Key),
            ContentType = contentType,
            SizeBytes = stored.SizeBytes,
        };
    }

    private static string ImageFolder(long userId) => $"reviews/u{userId}";

    private string PublicUrl(string key) => $"{_storage.PublicBaseUrl.TrimEnd('/')}{_storage.PublicRequestPath}/{key}";

    public async Task<PagedResult<ReviewResponse>> ListMineAsync(long userId, ReviewListQuery query, CancellationToken cancellationToken = default) =>
        MapPage(await reviews.ListAsync(userId, null, query.ProductId, StatusList(query.Status), query.Rating, query.Search, query, cancellationToken), author: true);

    public async Task<Result<ReviewResponse>> GetMineAsync(long userId, long reviewId, CancellationToken cancellationToken = default)
    {
        var data = await reviews.GetAsync(reviewId, userId, cancellationToken);
        return data is null ? NotFound : Map(data.Review, data.Images, author: true);
    }

    public async Task<PendingReviewsResponse> GetPendingAsync(long userId, CancellationToken cancellationToken = default)
    {
        var lines = await orderLookup.ListReviewableAsync(userId, 200, cancellationToken);
        var reviewed = (await reviews.ListByOrderItemsAsync(userId, lines.Select(l => l.OrderItemId).ToList(), cancellationToken))
            .Select(r => r.OrderItemId).ToHashSet();

        var sellerOrders = lines.GroupBy(l => l.SellerOrderId).Select(g => g.First()).ToList();
        var rated = (await reviews.ListSellerRatingsAsync(userId, sellerOrders.Select(s => s.SellerOrderId).ToList(), cancellationToken))
            .ToDictionary(r => r.SellerOrderId);

        return new PendingReviewsResponse
        {
            Items = lines.Where(l => !reviewed.Contains(l.OrderItemId)).Select(l => new ReviewableItemResponse
            {
                OrderItemId = l.OrderItemId,
                OrderNumber = l.OrderNumber,
                SubOrderNumber = l.SubOrderNumber,
                ProductId = l.ProductId,
                ProductName = l.ProductName,
                ProductSlug = l.ProductSlug,
                VariantText = l.VariantText,
                ImageUrl = l.ImageUrl,
                DeliveredAt = l.DeliveredAt,
            }).ToList(),
            Sellers = sellerOrders.Select(s => new SellerToRateResponse
            {
                SubOrderNumber = s.SubOrderNumber,
                OrderNumber = s.OrderNumber,
                SellerId = s.SellerId,
                DeliveredAt = s.DeliveredAt,
                Rating = rated.TryGetValue(s.SellerOrderId, out var r) ? (int?)r.Rating : null,
                Comment = rated.TryGetValue(s.SellerOrderId, out var c) ? c.Comment : null,
            }).ToList(),
        };
    }

    public Task<Result<ReviewResponse>> CreateAsync(long userId, SaveReviewRequest request, CancellationToken cancellationToken = default) =>
        SaveAsync(userId, null, request, cancellationToken);

    public Task<Result<ReviewResponse>> UpdateAsync(long userId, long reviewId, SaveReviewRequest request, CancellationToken cancellationToken = default) =>
        SaveAsync(userId, reviewId, request, cancellationToken);

    private async Task<Result<ReviewResponse>> SaveAsync(long userId, long? reviewId, SaveReviewRequest request, CancellationToken cancellationToken)
    {
        if (request.Rating is < 1 or > 5) return Error.Validation("Reviews.InvalidRating", "Choose a rating from 1 to 5 stars.");

        // Verified purchase: the buyer's own line, delivered and not cancelled.
        var item = await orderLookup.GetItemAsync(request.OrderItemId, userId, cancellationToken);
        if (item is null) return Error.NotFound("Reviews.ItemNotFound", "This item is not in your orders.");
        if (!item.CanReview)
            return Error.Conflict("Reviews.NotDelivered", "You can review an item after it has been delivered to you.");

        ReviewData? existing = null;
        if (reviewId is not null)
        {
            existing = await reviews.GetAsync(reviewId.Value, userId, cancellationToken);
            if (existing is null) return NotFound;
            if (existing.Review.OrderItemId != item.OrderItemId)
                return Error.Validation("Reviews.InvalidItem", "A review cannot be moved to another item.");
        }

        var images = await ResolveImagesAsync(userId, request.ImageKeys, existing, cancellationToken);
        if (images.IsFailure) return images.Error;

        var reviewerName = await ReviewerNameAsync(userId, cancellationToken);
        var publish = _options.AutoPublish;

        var saved = await WithUnitOfWorkAsync(async () =>
        {
            var result = await reviews.SaveAsync(new ReviewWrite(reviewId, userId, item, (byte)request.Rating, Clean(request.Title, 150),
                Clean(request.Body, 2000), reviewerName, images.Value, publish, RowVersion.Decode(request.RowVersion)), cancellationToken);

            if (result.Saved.Status == ReviewStatus.Published || result.Saved.PreviousStatus == ReviewStatus.Published)
                await RefreshProductRatingAsync(item.ProductId, cancellationToken);

            if (result.Saved.Status == ReviewStatus.Published)
                await NotifySellerOfReviewAsync(item.SellerId, item.ProductName, request.Rating, cancellationToken);
            return result;
        }, cancellationToken);

        await DeleteFilesAsync(saved.RemovedFileKeys, cancellationToken);
        logger.LogInformation("Review {ReviewId} saved for order line {OrderItemId} ({Status}).", saved.Saved.ReviewId, item.OrderItemId, saved.Saved.Status);
        return await GetMineAsync(userId, saved.Saved.ReviewId, cancellationToken);
    }

    /// <summary>Photo keys must be this buyer's uploads (or the review's current photos) and real images.</summary>
    private async Task<Result<IReadOnlyList<ReviewImageWrite>>> ResolveImagesAsync(long userId, IReadOnlyList<string>? keys, ReviewData? existing,
        CancellationToken cancellationToken)
    {
        var list = (keys ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()).Distinct(StringComparer.Ordinal).ToList();
        if (list.Count > _options.MaxImages) return Error.Validation("Reviews.TooManyPhotos", $"Attach up to {_options.MaxImages} photos.");

        var current = existing?.Images.Where(i => i.FileKey is not null).ToDictionary(i => i.FileKey!, StringComparer.Ordinal)
                      ?? new Dictionary<string, ReviewImageRecord>(StringComparer.Ordinal);
        var prefix = ImageFolder(userId) + "/";
        var invalid = Error.Validation("Reviews.InvalidPhoto", "One of the photos was not found. Please upload it again.");

        var result = new List<ReviewImageWrite>();
        foreach (var (key, i) in list.Select((k, i) => (k, i)))
        {
            if (current.TryGetValue(key, out var kept))
            {
                result.Add(new ReviewImageWrite(key, kept.Url, kept.ContentType ?? UploadInspector.Jpeg, i + 1));
                continue;
            }

            if (!key.StartsWith(prefix, StringComparison.Ordinal) || key.Contains("..", StringComparison.Ordinal)) return invalid;
            await using var file = await storage.OpenReadAsync(key, FileVisibility.Public, cancellationToken);
            if (file is null) return invalid;
            var head = new byte[16];
            var read = await file.ReadAsync(head, cancellationToken);
            var type = UploadInspector.Sniff(head.AsSpan(0, read));
            if (type is not (UploadInspector.Jpeg or UploadInspector.Png or UploadInspector.Webp))
                return Error.Validation("Reviews.InvalidPhoto", "One of the photos could not be read.");
            result.Add(new ReviewImageWrite(key, PublicUrl(key), type, i + 1));
        }
        return result;
    }

    public async Task<Result> DeleteAsync(long userId, long reviewId, CancellationToken cancellationToken = default)
    {
        var existing = await reviews.GetAsync(reviewId, userId, cancellationToken);
        if (existing is null) return NotFound;

        var deleted = await WithUnitOfWorkAsync(async () =>
        {
            var result = await reviews.DeleteAsync(reviewId, userId, cancellationToken);
            if (result.Deleted.PreviousStatus == ReviewStatus.Published)
                await RefreshProductRatingAsync(result.Deleted.ProductId, cancellationToken);
            return result;
        }, cancellationToken);

        await DeleteFilesAsync(deleted.RemovedFileKeys, cancellationToken);
        return Result.Success();
    }

    public async Task<Result<ReviewVoteResponse>> VoteAsync(long userId, long reviewId, bool helpful, CancellationToken cancellationToken = default)
    {
        var vote = await reviews.SetVoteAsync(reviewId, userId, helpful, cancellationToken);
        return new ReviewVoteResponse { HelpfulCount = vote.HelpfulCount, VotedByMe = vote.VotedByMe };
    }

    public async Task<Result<SellerRatingResponse>> RateSellerAsync(long userId, string subOrderNumber, SellerRatingRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Rating is < 1 or > 5) return Error.Validation("Reviews.InvalidRating", "Choose a rating from 1 to 5 stars.");
        var so = await orderLookup.GetSellerOrderAsync(subOrderNumber.Trim().ToUpperInvariant(), userId, cancellationToken);
        if (so is null) return Error.NotFound("Reviews.OrderNotFound", "Order not found.");
        if (so.DeliveredAt is null) return Error.Conflict("Reviews.NotDelivered", "You can rate the seller after your order is delivered.");

        var comment = Clean(request.Comment, 500);
        await WithUnitOfWorkAsync(async () =>
        {
            var stats = await reviews.SaveSellerRatingAsync(so.SellerOrderId, so.SellerId, userId, (byte)request.Rating, comment, cancellationToken);
            await ratings.SetSellerRatingAsync(so.SellerId, stats.RatingCount > 0 ? stats.AvgRating : null, cancellationToken);
            return 0;
        }, cancellationToken);

        return new SellerRatingResponse { SubOrderNumber = so.SubOrderNumber, Rating = request.Rating, Comment = comment };
    }

    public async Task<Result<QuestionResponse>> AskAsync(long userId, long productId, AskQuestionRequest request, CancellationToken cancellationToken = default)
    {
        var question = Clean(request.Question, 500);
        if (question is null || question.Length < 10)
            return Error.Validation("Reviews.QuestionTooShort", "Write your question in at least 10 characters.");

        var product = (await products.GetCardsAsync([productId], cancellationToken)).FirstOrDefault();
        if (product is null) return Error.NotFound("Reviews.ProductNotFound", "Product not found.");

        var asker = await ReviewerNameAsync(userId, cancellationToken);
        var seller = await SellerRecipientAsync(product.SellerId, cancellationToken);

        var questionId = await WithUnitOfWorkAsync(async () =>
        {
            var id = await reviews.CreateQuestionAsync(product.Id, product.SellerId, userId, asker, product.Name, product.Slug, question,
                cancellationToken);
            if (seller is not null)
                await outbox.NotifyAsync(TemplateCodes.SellerNewQuestion, seller, "/seller/questions", cancellationToken,
                    ("productName", product.Name), ("question", question));
            return id;
        }, cancellationToken);

        return new QuestionResponse
        {
            Id = questionId,
            ProductId = product.Id,
            ProductName = product.Name,
            ProductSlug = product.Slug,
            AskerName = asker,
            Question = question,
            Status = QuestionStatus.Published,
            CreatedAt = DateTime.UtcNow,
        };
    }

    // ---------------------------------------------------------------- Seller

    public async Task<Result<PagedResult<ReviewResponse>>> ListForSellerAsync(long userId, ReviewListQuery query, CancellationToken cancellationToken = default)
    {
        var sellerId = await SellerIdAsync(userId, cancellationToken);
        if (sellerId.IsFailure) return sellerId.Error;
        // Sellers see published and hidden reviews of their products, never pending or rejected ones.
        var statuses = StatusList(query.Status) ?? "2,4";
        statuses = string.Join(",", statuses.Split(',').Where(s => s is "2" or "4"));
        if (statuses.Length == 0) statuses = "2,4";
        return MapPage(await reviews.ListAsync(null, sellerId.Value, query.ProductId, statuses, query.Rating, query.Search, query, cancellationToken));
    }

    public async Task<Result<PagedResult<QuestionResponse>>> ListSellerQuestionsAsync(long userId, QuestionListQuery query,
        CancellationToken cancellationToken = default)
    {
        var sellerId = await SellerIdAsync(userId, cancellationToken);
        if (sellerId.IsFailure) return sellerId.Error;
        return MapQuestions(await reviews.ListQuestionsAsync(sellerId.Value, query.ProductId, query.Unanswered, QuestionStatus.Published,
            query.Search, query, cancellationToken));
    }

    public async Task<Result<QuestionResponse>> AnswerAsSellerAsync(long userId, long questionId, AnswerQuestionRequest request,
        CancellationToken cancellationToken = default)
    {
        var seller = await sellers.GetByOwnerAsync(userId, cancellationToken);
        if (seller is not { Status: SellerStatus.Approved }) return SellerNotApproved;
        return await AnswerAsync(userId, seller.Id, string.IsNullOrWhiteSpace(seller.StoreName) ? "Seller" : seller.StoreName!, questionId, request,
            cancellationToken);
    }

    // ---------------------------------------------------------------- Admin

    public async Task<PagedResult<ReviewResponse>> ListAllAsync(ReviewListQuery query, CancellationToken cancellationToken = default) =>
        MapPage(await reviews.ListAsync(null, null, query.ProductId, StatusList(query.Status), query.Rating, query.Search, query, cancellationToken));

    public Task<Result<ReviewResponse>> PublishAsync(long adminId, long reviewId, CancellationToken cancellationToken = default) =>
        ModerateAsync(adminId, reviewId, ReviewStatus.Published, null, cancellationToken);

    public Task<Result<ReviewResponse>> RejectAsync(long adminId, long reviewId, ModerateReviewRequest request, CancellationToken cancellationToken = default) =>
        string.IsNullOrWhiteSpace(request.Reason)
            ? Task.FromResult<Result<ReviewResponse>>(Error.Validation("Reviews.ReasonRequired", "Give the reason for rejecting the review."))
            : ModerateAsync(adminId, reviewId, ReviewStatus.Rejected, request.Reason, cancellationToken);

    public Task<Result<ReviewResponse>> HideAsync(long adminId, long reviewId, ModerateReviewRequest request, CancellationToken cancellationToken = default) =>
        ModerateAsync(adminId, reviewId, ReviewStatus.Hidden, request.Reason, cancellationToken);

    private async Task<Result<ReviewResponse>> ModerateAsync(long adminId, long reviewId, ReviewStatus toStatus, string? reason,
        CancellationToken cancellationToken)
    {
        var current = await reviews.GetAsync(reviewId, null, cancellationToken);
        if (current is null) return NotFound;
        var reviewer = await UserRecipientAsync(current.Review.UserId, cancellationToken);
        var cleanReason = Clean(reason, 300);

        await WithUnitOfWorkAsync(async () =>
        {
            var m = await reviews.ModerateAsync(reviewId, toStatus, cleanReason, adminId, cancellationToken);
            if (!m.Changed) return 0;

            if (m.FromStatus == ReviewStatus.Published || m.ToStatus == ReviewStatus.Published)
                await RefreshProductRatingAsync(m.ProductId, cancellationToken);

            var productLink = string.IsNullOrWhiteSpace(m.ProductSlug) ? "/account/reviews" : $"/products/{m.ProductSlug}";
            if (m.ToStatus == ReviewStatus.Published && m.FromStatus != ReviewStatus.Hidden)
            {
                if (reviewer is not null)
                    await outbox.NotifyAsync(TemplateCodes.ReviewPublished, reviewer, productLink, cancellationToken,
                        ("productName", m.ProductName), ("rating", m.Rating.ToString()));
                await NotifySellerOfReviewAsync(m.SellerId, m.ProductName, m.Rating, cancellationToken);
            }
            else if (m.ToStatus == ReviewStatus.Rejected && reviewer is not null)
                await outbox.NotifyAsync(TemplateCodes.ReviewRejected, reviewer, "/account/reviews", cancellationToken,
                    ("productName", m.ProductName), ("reason", cleanReason));
            return 0;
        }, cancellationToken);

        logger.LogInformation("Review {ReviewId} moderated to {Status} by admin {AdminId}.", reviewId, toStatus, adminId);
        var data = await reviews.GetAsync(reviewId, null, cancellationToken);
        return data is null ? NotFound : Map(data.Review, data.Images, author: false);
    }

    public async Task<PagedResult<QuestionResponse>> ListAllQuestionsAsync(QuestionListQuery query, CancellationToken cancellationToken = default)
    {
        QuestionStatus? status = Enum.TryParse<QuestionStatus>(query.Status, true, out var s) ? s : null;
        return MapQuestions(await reviews.ListQuestionsAsync(null, query.ProductId, query.Unanswered, status, query.Search, query, cancellationToken));
    }

    public async Task<Result> SetQuestionStatusAsync(long adminId, long questionId, QuestionStatus status, CancellationToken cancellationToken = default)
    {
        await reviews.SetQuestionStatusAsync(questionId, status, adminId, cancellationToken);
        return Result.Success();
    }

    public async Task<Result> SetAnswerStatusAsync(long adminId, long answerId, QuestionStatus status, CancellationToken cancellationToken = default)
    {
        await reviews.SetAnswerStatusAsync(answerId, status, adminId, cancellationToken);
        return Result.Success();
    }

    public Task<Result<QuestionResponse>> AnswerAsAdminAsync(long adminId, long questionId, AnswerQuestionRequest request,
        CancellationToken cancellationToken = default) =>
        AnswerAsync(adminId, null, VientoName, questionId, request, cancellationToken);

    // ---------------------------------------------------------------- Helpers

    private async Task<Result<QuestionResponse>> AnswerAsync(long userId, long? sellerId, string authorName, long questionId,
        AnswerQuestionRequest request, CancellationToken cancellationToken)
    {
        var answer = Clean(request.Answer, 1000);
        if (answer is null) return Error.Validation("Reviews.AnswerRequired", "Write an answer.");

        var created = await WithUnitOfWorkAsync(async () =>
        {
            var a = await reviews.CreateAnswerAsync(questionId, userId, sellerId, authorName, answer, cancellationToken);
            var asker = await UserRecipientAsync(a.AskerUserId, cancellationToken);
            if (asker is not null)
            {
                var link = string.IsNullOrWhiteSpace(a.ProductSlug) ? "/" : $"/products/{a.ProductSlug}#questions";
                await outbox.NotifyAsync(TemplateCodes.QuestionAnswered, asker, link, cancellationToken,
                    ("productName", a.ProductName), ("question", a.Question), ("answer", answer));
            }
            return a;
        }, cancellationToken);

        var page = await reviews.ListQuestionsAsync(sellerId, created.ProductId, false, null, null,
            new PagedRequest { PageNumber = 1, PageSize = 100 }, cancellationToken);
        var question = MapQuestions(page).Items.FirstOrDefault(q => q.Id == questionId);
        return question is null ? Error.NotFound("Reviews.QuestionNotFound", "Question not found.") : question;
    }

    private async Task RefreshProductRatingAsync(long productId, CancellationToken cancellationToken)
    {
        var stats = await reviews.GetProductStatsAsync(productId, cancellationToken);
        await ratings.SetProductRatingAsync(productId, stats.AvgRating, stats.RatingCount, cancellationToken);
    }

    private async Task NotifySellerOfReviewAsync(long sellerId, string productName, int rating, CancellationToken cancellationToken)
    {
        var seller = await SellerRecipientAsync(sellerId, cancellationToken);
        if (seller is not null)
            await outbox.NotifyAsync(TemplateCodes.SellerNewReview, seller, "/seller/reviews", cancellationToken,
                ("productName", productName), ("rating", rating.ToString()));
    }

    /// <summary>"Priya S." from the buyer's profile, or "VIENTO customer".</summary>
    private async Task<string> ReviewerNameAsync(long userId, CancellationToken cancellationToken)
    {
        var user = await users.GetAuthByIdAsync(userId, cancellationToken);
        if (user?.User.PersonId is not { } personId) return FallbackName;
        var person = await persons.GetByIdAsync(personId, cancellationToken);
        var first = person?.FirstName?.Trim();
        if (string.IsNullOrEmpty(first)) return FallbackName;
        var last = person!.LastName?.Trim();
        var name = string.IsNullOrEmpty(last) ? first : $"{first} {char.ToUpperInvariant(last[0])}.";
        return name.Length > 60 ? name[..60] : name;
    }

    private async Task<NotificationRecipient?> UserRecipientAsync(long userId, CancellationToken cancellationToken)
    {
        var user = await users.GetAuthByIdAsync(userId, cancellationToken);
        if (user is null) return null;
        string? name = null, email = user.User.Email;
        if (user.User.PersonId is { } personId)
        {
            var person = await persons.GetByIdAsync(personId, cancellationToken);
            name = person?.FirstName;
            email ??= person?.Email;
        }
        return new NotificationRecipient(user.User.Id, user.User.MobileE164, email, name);
    }

    private async Task<NotificationRecipient?> SellerRecipientAsync(long sellerId, CancellationToken cancellationToken)
    {
        var seller = await sellers.GetByIdAsync(sellerId, cancellationToken);
        var contact = (await sellerInfo.GetContactsAsync([sellerId], cancellationToken)).FirstOrDefault();
        if (seller is null && contact is null) return null;
        return new NotificationRecipient(seller?.OwnerUserId, contact?.OwnerMobileE164, contact?.Email,
            contact?.OwnerFirstName ?? contact?.StoreName ?? seller?.StoreName);
    }

    private async Task<Result<long>> SellerIdAsync(long userId, CancellationToken cancellationToken)
    {
        var seller = await sellers.GetByOwnerAsync(userId, cancellationToken);
        return seller is { Status: SellerStatus.Approved } ? seller.Id : SellerNotApproved;
    }

    private async Task DeleteFilesAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken)
    {
        foreach (var key in keys)
        {
            try
            {
                await storage.DeleteAsync(key, FileVisibility.Public, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not delete review photo {Key}.", key);
            }
        }
    }

    private async Task<T> WithUnitOfWorkAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken)
    {
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var result = await work();
            await unitOfWork.CommitAsync(cancellationToken);
            return result;
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    /// <summary>"pending,published" to "1,2"; null when nothing valid was given.</summary>
    private static string? StatusList(string? statuses)
    {
        if (string.IsNullOrWhiteSpace(statuses)) return null;
        var values = statuses.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => Enum.TryParse<ReviewStatus>(s, true, out var v) && Enum.IsDefined(v) ? (byte?)v : null)
            .Where(v => v is not null)
            .Distinct()
            .ToList();
        return values.Count == 0 ? null : string.Join(",", values);
    }

    private static string? Clean(string? value, int max)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) return null;
        return v.Length > max ? v[..max] : v;
    }

    private static PagedResult<ReviewResponse> MapPage(PagedWithImages<ReviewRecord> data, bool author = false)
    {
        var images = data.Images.ToLookup(i => i.ReviewId);
        var items = data.Page.Items.Select(r => Map(r, images[r.Id].ToList(), author)).ToList();
        return new PagedResult<ReviewResponse>(items, data.Page.TotalCount, data.Page.PageNumber, data.Page.PageSize);
    }

    private static ReviewResponse Map(ReviewRecord r, IReadOnlyList<ReviewImageRecord> images, bool author) => new()
    {
        Id = r.Id,
        ProductId = r.ProductId,
        ProductName = r.ProductName,
        ProductSlug = r.ProductSlug,
        ImageUrl = r.ImageUrl,
        VariantText = r.VariantText,
        OrderItemId = r.OrderItemId,
        Rating = r.Rating,
        Title = r.Title,
        Body = r.Body,
        ReviewerName = r.ReviewerName,
        IsVerifiedPurchase = r.IsVerifiedPurchase,
        Status = r.Status,
        RejectReason = r.RejectReason,
        HelpfulCount = r.HelpfulCount,
        Images = images.Select(i => new ReviewImageResponse { Id = i.Id, Url = i.Url, Key = author ? i.FileKey : null }).ToList(),
        PublishedAt = r.PublishedAt,
        CreatedAt = r.CreatedAt,
        UpdatedAt = r.UpdatedAt,
        RowVersion = author ? RowVersion.Encode(r.RowVer) : null,
    };

    private static PagedResult<QuestionResponse> MapQuestions(QuestionPage data)
    {
        var answers = data.Answers.ToLookup(a => a.QuestionId);
        var items = data.Page.Items.Select(q => new QuestionResponse
        {
            Id = q.Id,
            ProductId = q.ProductId,
            ProductName = q.ProductName,
            ProductSlug = q.ProductSlug,
            AskerName = q.AskerName,
            Question = q.Question,
            Status = q.Status,
            AnswerCount = q.AnswerCount,
            CreatedAt = q.CreatedAt,
            Answers = answers[q.Id].Select(a => new AnswerResponse
            {
                Id = a.Id,
                AuthorType = a.AuthorType,
                AuthorName = a.AuthorName,
                Answer = a.Answer,
                Status = a.Status,
                CreatedAt = a.CreatedAt,
            }).ToList(),
        }).ToList();
        return new PagedResult<QuestionResponse>(items, data.Page.TotalCount, data.Page.PageNumber, data.Page.PageSize);
    }
}
