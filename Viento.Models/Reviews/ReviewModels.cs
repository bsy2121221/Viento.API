using System.ComponentModel.DataAnnotations;
using Viento.Models.Common;
using Viento.Models.Ordering;

namespace Viento.Models.Reviews;

/// <summary>Values match reviews.Reviews.Status.</summary>
public enum ReviewStatus : byte
{
    Pending = 1,
    Published = 2,
    Rejected = 3,
    Hidden = 4,
}

/// <summary>Values match reviews.ProductQuestions.Status and reviews.ProductAnswers.Status.</summary>
public enum QuestionStatus : byte
{
    Published = 1,
    Hidden = 2,
}

/// <summary>Values match reviews.ProductAnswers.AuthorType.</summary>
public enum AnswerAuthorType : byte
{
    Seller = 1,
    Viento = 2,
}

// ------------------------------------------------------------------ Database records

/// <summary>ordering.usp_OrderItem_GetForReview / usp_OrderItem_ListReviewable.</summary>
public sealed class ReviewableItemRecord
{
    public long OrderItemId { get; init; }
    public long OrderId { get; init; }
    public string OrderNumber { get; init; } = string.Empty;
    public long SellerOrderId { get; init; }
    public string SubOrderNumber { get; init; } = string.Empty;
    public long SellerId { get; init; }
    public long ProductId { get; init; }
    public long? VariantId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string? ProductSlug { get; init; }
    public string? VariantText { get; init; }
    public string? ImageUrl { get; init; }
    public OrderStatus Status { get; init; }
    public DateTime? DeliveredAt { get; init; }
    public bool CanReview { get; init; }
}

/// <summary>ordering.usp_SellerOrder_GetForRating.</summary>
public sealed class SellerOrderForRatingRecord
{
    public long SellerOrderId { get; init; }
    public string SubOrderNumber { get; init; } = string.Empty;
    public long SellerId { get; init; }
    public string? StoreName { get; init; }
    public DateTime? DeliveredAt { get; init; }
    public OrderStatus Status { get; init; }
}

/// <summary>reviews.usp_Review_Get / usp_Review_List.</summary>
public sealed class ReviewRecord
{
    public long Id { get; init; }
    public long ProductId { get; init; }
    public long? VariantId { get; init; }
    public long OrderItemId { get; init; }
    public long SellerOrderId { get; init; }
    public long SellerId { get; init; }
    public long UserId { get; init; }
    public byte Rating { get; init; }
    public string? Title { get; init; }
    public string? Body { get; init; }
    public string ReviewerName { get; init; } = string.Empty;
    public string ProductName { get; init; } = string.Empty;
    public string? ProductSlug { get; init; }
    public string? ImageUrl { get; init; }
    public string? VariantText { get; init; }
    public bool IsVerifiedPurchase { get; init; }
    public ReviewStatus Status { get; init; }
    public string? RejectReason { get; init; }
    public int HelpfulCount { get; init; }
    public byte ImageCount { get; init; }
    public DateTime? PublishedAt { get; init; }
    public DateTime? ModeratedAt { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public byte[] RowVer { get; init; } = [];
}

public sealed class ReviewImageRecord
{
    public long Id { get; init; }
    public long ReviewId { get; init; }
    public string? FileKey { get; init; }
    public string Url { get; init; } = string.Empty;
    public string? ContentType { get; init; }
    public int SortOrder { get; init; }
}

public sealed record ReviewData(ReviewRecord Review, IReadOnlyList<ReviewImageRecord> Images);

/// <summary>reviews.usp_Review_ListPublic, result set 1.</summary>
public sealed class PublicReviewRecord
{
    public long Id { get; init; }
    public long ProductId { get; init; }
    public byte Rating { get; init; }
    public string? Title { get; init; }
    public string? Body { get; init; }
    public string ReviewerName { get; init; } = string.Empty;
    public string? VariantText { get; init; }
    public bool IsVerifiedPurchase { get; init; }
    public int HelpfulCount { get; init; }
    public DateTime? PublishedAt { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public bool VotedByMe { get; init; }
    public bool IsMine { get; init; }
}

public sealed record PagedWithImages<T>(PagedResult<T> Page, IReadOnlyList<ReviewImageRecord> Images);

public sealed class ReviewSummaryRecord
{
    public decimal AvgRating { get; init; }
    public int RatingCount { get; init; }
    public int Stars1 { get; init; }
    public int Stars2 { get; init; }
    public int Stars3 { get; init; }
    public int Stars4 { get; init; }
    public int Stars5 { get; init; }
    public int WithPhotosCount { get; init; }
    public int WithTextCount { get; init; }
}

public sealed class ReviewSavedRecord
{
    public long ReviewId { get; init; }
    public ReviewStatus Status { get; init; }
    public ReviewStatus? PreviousStatus { get; init; }
    public long ProductId { get; init; }
}

public sealed record ReviewSaveResult(ReviewSavedRecord Saved, IReadOnlyList<string> RemovedFileKeys);

public sealed class ReviewDeletedRecord
{
    public long ProductId { get; init; }
    public ReviewStatus PreviousStatus { get; init; }
}

public sealed record ReviewDeleteResult(ReviewDeletedRecord Deleted, IReadOnlyList<string> RemovedFileKeys);

/// <summary>reviews.usp_Review_Moderate.</summary>
public sealed class ReviewModeratedRecord
{
    public long ReviewId { get; init; }
    public long ProductId { get; init; }
    public long SellerId { get; init; }
    public long UserId { get; init; }
    public byte Rating { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string? ProductSlug { get; init; }
    public ReviewStatus FromStatus { get; init; }
    public ReviewStatus ToStatus { get; init; }
    public bool Changed { get; init; }
}

public sealed class RatingStatsRecord
{
    public decimal AvgRating { get; init; }
    public int RatingCount { get; init; }
}

public sealed class SellerRatingStatsRecord
{
    public long SellerId { get; init; }
    public decimal? AvgRating { get; init; }
    public int RatingCount { get; init; }
}

public sealed class ReviewVoteRecord
{
    public int HelpfulCount { get; init; }
    public bool VotedByMe { get; init; }
}

/// <summary>reviews.usp_Review_ListByOrderItems.</summary>
public sealed class ReviewLinkRecord
{
    public long OrderItemId { get; init; }
    public long ReviewId { get; init; }
    public ReviewStatus Status { get; init; }
    public byte Rating { get; init; }
}

/// <summary>reviews.usp_SellerRating_ListBySellerOrders.</summary>
public sealed class SellerRatingRecord
{
    public long SellerOrderId { get; init; }
    public byte Rating { get; init; }
    public string? Comment { get; init; }
    public DateTime RatedAt { get; init; }
}

public sealed class QuestionRecord
{
    public long Id { get; init; }
    public long ProductId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string? ProductSlug { get; init; }
    public long SellerId { get; init; }
    public long UserId { get; init; }
    public string AskerName { get; init; } = string.Empty;
    public string Question { get; init; } = string.Empty;
    public QuestionStatus Status { get; init; }
    public int AnswerCount { get; init; }
    public DateTime? LastAnsweredAt { get; init; }
    public DateTime CreatedAt { get; init; }
}

public sealed class AnswerRecord
{
    public long Id { get; init; }
    public long QuestionId { get; init; }
    public AnswerAuthorType AuthorType { get; init; }
    public string AuthorName { get; init; } = string.Empty;
    public string Answer { get; init; } = string.Empty;
    public QuestionStatus Status { get; init; }
    public DateTime CreatedAt { get; init; }
}

public sealed record QuestionPage(PagedResult<QuestionRecord> Page, IReadOnlyList<AnswerRecord> Answers);

/// <summary>reviews.usp_Answer_Create.</summary>
public sealed class AnswerCreatedRecord
{
    public long AnswerId { get; init; }
    public long QuestionId { get; init; }
    public long AskerUserId { get; init; }
    public string AskerName { get; init; } = string.Empty;
    public long ProductId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string? ProductSlug { get; init; }
    public string Question { get; init; } = string.Empty;
}

public sealed record ReviewImageWrite(string FileKey, string Url, string ContentType, int SortOrder);

public sealed record ReviewWrite(
    long? ReviewId,
    long UserId,
    ReviewableItemRecord Item,
    byte Rating,
    string? Title,
    string? Body,
    string ReviewerName,
    IReadOnlyList<ReviewImageWrite> Images,
    bool Publish,
    byte[]? RowVersion);

// ------------------------------------------------------------------ API requests

/// <summary>A buyer's review of a delivered order line. Upload photos first (POST me/reviews/images) and pass their keys.</summary>
public sealed class SaveReviewRequest
{
    [Range(1, long.MaxValue)]
    public long OrderItemId { get; init; }

    [Range(1, 5)]
    public int Rating { get; init; }

    [StringLength(150)]
    public string? Title { get; init; }

    [StringLength(2000)]
    public string? Body { get; init; }

    /// <summary>Up to 5 photo keys from POST me/reviews/images (or the keys of the review's current photos).</summary>
    public IReadOnlyList<string>? ImageKeys { get; init; }

    /// <summary>Edit only: rowVersion from the last read (optional).</summary>
    public string? RowVersion { get; init; }
}

public sealed class SellerRatingRequest
{
    [Range(1, 5)]
    public int Rating { get; init; }

    [StringLength(500)]
    public string? Comment { get; init; }
}

public sealed class ReviewVoteRequest
{
    /// <summary>true = mark as helpful, false = remove the mark.</summary>
    public bool Helpful { get; init; } = true;
}

public sealed class AskQuestionRequest
{
    [Required, StringLength(500, MinimumLength = 10)]
    public string Question { get; init; } = string.Empty;
}

public sealed class AnswerQuestionRequest
{
    [Required, StringLength(1000, MinimumLength = 2)]
    public string Answer { get; init; } = string.Empty;
}

public sealed class ModerateReviewRequest
{
    /// <summary>Required to reject; optional to hide (shown to the reviewer).</summary>
    [StringLength(300)]
    public string? Reason { get; init; }
}

/// <summary>Product page reviews. sortBy: recent (default), helpful, rating_high, rating_low.</summary>
public sealed class PublicReviewQuery : PagedRequest
{
    /// <summary>Only reviews with this many stars (1-5).</summary>
    [Range(1, 5)]
    public int? Rating { get; init; }

    public bool WithPhotos { get; init; }
}

/// <summary>Reviews for the buyer, seller or admin. status: pending, published, rejected, hidden (comma-separated). sortBy: createdAt, rating, helpful.</summary>
public sealed class ReviewListQuery : PagedRequest
{
    public string? Status { get; init; }

    [Range(1, 5)]
    public int? Rating { get; init; }

    public string? Search { get; init; }
    public long? ProductId { get; init; }
}

/// <summary>Questions for the seller or admin. status: published or hidden.</summary>
public sealed class QuestionListQuery : PagedRequest
{
    public bool Unanswered { get; init; }
    public string? Status { get; init; }
    public string? Search { get; init; }
    public long? ProductId { get; init; }
}

// ------------------------------------------------------------------ API responses

public sealed class ReviewImageResponse
{
    public long Id { get; init; }
    public string Url { get; init; } = string.Empty;

    /// <summary>Storage key (author views only): send it back in imageKeys to keep the photo when editing.</summary>
    public string? Key { get; init; }
}

/// <summary>A review as its author, the seller or an admin sees it.</summary>
public sealed class ReviewResponse
{
    public long Id { get; init; }
    public long ProductId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string? ProductSlug { get; init; }
    public string? ImageUrl { get; init; }
    public string? VariantText { get; init; }
    public long OrderItemId { get; init; }
    public int Rating { get; init; }
    public string? Title { get; init; }
    public string? Body { get; init; }
    public string ReviewerName { get; init; } = string.Empty;
    public bool IsVerifiedPurchase { get; init; }
    public ReviewStatus Status { get; init; }
    public string? RejectReason { get; init; }
    public int HelpfulCount { get; init; }
    public IReadOnlyList<ReviewImageResponse> Images { get; init; } = [];
    public DateTime? PublishedAt { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public string? RowVersion { get; init; }
}

/// <summary>A published review on the product page.</summary>
public sealed class PublicReviewResponse
{
    public long Id { get; init; }
    public int Rating { get; init; }
    public string? Title { get; init; }
    public string? Body { get; init; }
    public string ReviewerName { get; init; } = string.Empty;
    public string? VariantText { get; init; }
    public bool IsVerifiedPurchase { get; init; }
    public int HelpfulCount { get; init; }
    public bool VotedByMe { get; init; }
    public bool IsMine { get; init; }
    public IReadOnlyList<ReviewImageResponse> Images { get; init; } = [];
    public DateTime? PublishedAt { get; init; }
    public bool IsEdited { get; init; }
}

public sealed class RatingBucketResponse
{
    public int Stars { get; init; }
    public int Count { get; init; }
}

public sealed class ReviewSummaryResponse
{
    public decimal AvgRating { get; init; }
    public int RatingCount { get; init; }

    /// <summary>5 stars first.</summary>
    public IReadOnlyList<RatingBucketResponse> Distribution { get; init; } = [];

    public int WithPhotosCount { get; init; }
    public int WithTextCount { get; init; }
}

/// <summary>An uploaded review photo: send Key in imageKeys; Url is for the preview.</summary>
public sealed class ReviewPhotoUploadResponse
{
    public string Key { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
}

public sealed class ReviewVoteResponse
{
    public int HelpfulCount { get; init; }
    public bool VotedByMe { get; init; }
}

/// <summary>A delivered order line the buyer has not reviewed yet.</summary>
public sealed class ReviewableItemResponse
{
    public long OrderItemId { get; init; }
    public string OrderNumber { get; init; } = string.Empty;
    public string SubOrderNumber { get; init; } = string.Empty;
    public long ProductId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string? ProductSlug { get; init; }
    public string? VariantText { get; init; }
    public string? ImageUrl { get; init; }
    public DateTime? DeliveredAt { get; init; }
}

/// <summary>A delivered seller order the buyer can rate (Rating is set once they have).</summary>
public sealed class SellerToRateResponse
{
    public string SubOrderNumber { get; init; } = string.Empty;
    public string OrderNumber { get; init; } = string.Empty;
    public long SellerId { get; init; }
    public DateTime? DeliveredAt { get; init; }
    public int? Rating { get; init; }
    public string? Comment { get; init; }
}

public sealed class PendingReviewsResponse
{
    public IReadOnlyList<ReviewableItemResponse> Items { get; init; } = [];
    public IReadOnlyList<SellerToRateResponse> Sellers { get; init; } = [];
}

public sealed class SellerRatingResponse
{
    public string SubOrderNumber { get; init; } = string.Empty;
    public int Rating { get; init; }
    public string? Comment { get; init; }
}

public sealed class AnswerResponse
{
    public long Id { get; init; }
    public AnswerAuthorType AuthorType { get; init; }
    public string AuthorName { get; init; } = string.Empty;
    public string Answer { get; init; } = string.Empty;
    public QuestionStatus Status { get; init; }
    public DateTime CreatedAt { get; init; }
}

public sealed class QuestionResponse
{
    public long Id { get; init; }
    public long ProductId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string? ProductSlug { get; init; }
    public string AskerName { get; init; } = string.Empty;
    public string Question { get; init; } = string.Empty;
    public QuestionStatus Status { get; init; }
    public int AnswerCount { get; init; }
    public DateTime CreatedAt { get; init; }
    public IReadOnlyList<AnswerResponse> Answers { get; init; } = [];
}
