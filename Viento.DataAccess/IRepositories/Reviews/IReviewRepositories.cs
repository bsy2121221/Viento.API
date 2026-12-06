using Viento.Models.Common;
using Viento.Models.Reviews;

namespace Viento.DataAccess.IRepositories.Reviews;

/// <summary>reviews schema: product reviews, photos, helpful votes, seller ratings and product Q&amp;A.</summary>
public interface IReviewRepository
{
    Task<ReviewSaveResult> SaveAsync(ReviewWrite values, CancellationToken cancellationToken = default);

    Task<ReviewDeleteResult> DeleteAsync(long reviewId, long userId, CancellationToken cancellationToken = default);

    Task<ReviewModeratedRecord> ModerateAsync(long reviewId, ReviewStatus toStatus, string? reason, long byUserId,
        CancellationToken cancellationToken = default);

    /// <summary>Average and count of the product's published reviews.</summary>
    Task<RatingStatsRecord> GetProductStatsAsync(long productId, CancellationToken cancellationToken = default);

    Task<ReviewSummaryRecord> GetSummaryAsync(long productId, CancellationToken cancellationToken = default);

    Task<ReviewData?> GetAsync(long reviewId, long? userId, CancellationToken cancellationToken = default);

    Task<PagedWithImages<PublicReviewRecord>> ListPublicAsync(long productId, int? rating, bool withPhotos, long? viewerUserId,
        PagedRequest paging, CancellationToken cancellationToken = default);

    Task<PagedWithImages<ReviewRecord>> ListAsync(long? userId, long? sellerId, long? productId, string? statuses, int? rating,
        string? search, PagedRequest paging, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReviewLinkRecord>> ListByOrderItemsAsync(long userId, IReadOnlyList<long> orderItemIds,
        CancellationToken cancellationToken = default);

    Task<ReviewVoteRecord> SetVoteAsync(long reviewId, long userId, bool helpful, CancellationToken cancellationToken = default);

    Task<SellerRatingStatsRecord> SaveSellerRatingAsync(long sellerOrderId, long sellerId, long userId, byte rating, string? comment,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SellerRatingRecord>> ListSellerRatingsAsync(long userId, IReadOnlyList<long> sellerOrderIds,
        CancellationToken cancellationToken = default);

    Task<long> CreateQuestionAsync(long productId, long sellerId, long userId, string askerName, string productName, string? productSlug,
        string question, CancellationToken cancellationToken = default);

    Task<QuestionPage> ListPublicQuestionsAsync(long productId, PagedRequest paging, CancellationToken cancellationToken = default);

    Task<QuestionPage> ListQuestionsAsync(long? sellerId, long? productId, bool unanswered, QuestionStatus? status, string? search,
        PagedRequest paging, CancellationToken cancellationToken = default);

    Task SetQuestionStatusAsync(long questionId, QuestionStatus status, long byUserId, CancellationToken cancellationToken = default);

    /// <param name="sellerId">The answering seller (must own the question's product), or null for a VIENTO answer.</param>
    Task<AnswerCreatedRecord> CreateAnswerAsync(long questionId, long userId, long? sellerId, string authorName, string answer,
        CancellationToken cancellationToken = default);

    Task SetAnswerStatusAsync(long answerId, QuestionStatus status, long byUserId, CancellationToken cancellationToken = default);
}

/// <summary>ordering schema reads used by reviews: the verified-purchase check and the buyer's delivered lines.</summary>
public interface IReviewOrderLookup
{
    Task<ReviewableItemRecord?> GetItemAsync(long orderItemId, long userId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReviewableItemRecord>> ListReviewableAsync(long userId, int top, CancellationToken cancellationToken = default);

    Task<SellerOrderForRatingRecord?> GetSellerOrderAsync(string subOrderNumber, long userId, CancellationToken cancellationToken = default);
}

/// <summary>Writes the rating summaries owned by other modules: catalog.Products and sellers.Sellers.</summary>
public interface IRatingSummaryWriter
{
    Task SetProductRatingAsync(long productId, decimal avgRating, int ratingCount, CancellationToken cancellationToken = default);

    Task SetSellerRatingAsync(long sellerId, decimal? rating, CancellationToken cancellationToken = default);
}
