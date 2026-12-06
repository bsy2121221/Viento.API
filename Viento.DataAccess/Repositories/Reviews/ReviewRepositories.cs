using Dapper;
using Viento.DataAccess.Execution;
using Viento.DataAccess.IRepositories.Reviews;
using Viento.Models.Common;
using Viento.Models.Reviews;

namespace Viento.DataAccess.Repositories.Reviews;

internal sealed class ReviewRepository(IStoredProcedureExecutor sp) : IReviewRepository
{
    public Task<ReviewSaveResult> SaveAsync(ReviewWrite v, CancellationToken cancellationToken = default)
    {
        var images = Tvp.Create("[reviews].[ReviewImageTvp]", t =>
        {
            t.Columns.Add("FileKey", typeof(string));
            t.Columns.Add("Url", typeof(string));
            t.Columns.Add("ContentType", typeof(string));
            t.Columns.Add("SortOrder", typeof(int));
        }, v.Images.Select(i => new object?[] { i.FileKey, i.Url, i.ContentType, i.SortOrder }));

        return sp.QueryMultipleAsync("[reviews].[usp_Review_Save]", new
        {
            v.ReviewId,
            v.UserId,
            v.Item.OrderItemId,
            v.Item.ProductId,
            v.Item.VariantId,
            v.Item.SellerOrderId,
            v.Item.SellerId,
            v.Rating,
            v.Title,
            v.Body,
            v.ReviewerName,
            v.Item.ProductName,
            v.Item.ProductSlug,
            v.Item.ImageUrl,
            v.Item.VariantText,
            Images = images,
            v.Publish,
            RowVer = v.RowVersion,
        }, async grid => new ReviewSaveResult(
            await grid.ReadSingleAsync<ReviewSavedRecord>(),
            (await grid.ReadAsync<string>()).AsList()), cancellationToken);
    }

    public Task<ReviewDeleteResult> DeleteAsync(long reviewId, long userId, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[reviews].[usp_Review_Delete]", new { ReviewId = reviewId, UserId = userId }, async grid =>
            new ReviewDeleteResult(
                await grid.ReadSingleAsync<ReviewDeletedRecord>(),
                (await grid.ReadAsync<string>()).AsList()), cancellationToken);

    public async Task<ReviewModeratedRecord> ModerateAsync(long reviewId, ReviewStatus toStatus, string? reason, long byUserId,
        CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<ReviewModeratedRecord>("[reviews].[usp_Review_Moderate]",
            new { ReviewId = reviewId, ToStatus = (byte)toStatus, Reason = reason, ByUserId = byUserId }, cancellationToken))!;

    public async Task<RatingStatsRecord> GetProductStatsAsync(long productId, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<RatingStatsRecord>("[reviews].[usp_Review_ProductStats]", new { ProductId = productId },
            cancellationToken))!;

    public async Task<ReviewSummaryRecord> GetSummaryAsync(long productId, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<ReviewSummaryRecord>("[reviews].[usp_Review_Summary]", new { ProductId = productId },
            cancellationToken)) ?? new ReviewSummaryRecord();

    public Task<ReviewData?> GetAsync(long reviewId, long? userId, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[reviews].[usp_Review_Get]", new { ReviewId = reviewId, UserId = userId }, async grid =>
        {
            var review = await grid.ReadSingleOrDefaultAsync<ReviewRecord>();
            var images = (await grid.ReadAsync<ReviewImageRecord>()).AsList();
            return review is null ? null : new ReviewData(review, images);
        }, cancellationToken);

    public Task<PagedWithImages<PublicReviewRecord>> ListPublicAsync(long productId, int? rating, bool withPhotos, long? viewerUserId,
        PagedRequest paging, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[reviews].[usp_Review_ListPublic]", new
        {
            ProductId = productId,
            Rating = (byte?)rating,
            WithPhotos = withPhotos,
            ViewerUserId = viewerUserId,
            paging.PageNumber,
            paging.PageSize,
            paging.SortBy,
            paging.SortDir,
        }, async grid => await ReadPageAsync<PublicReviewRecord>(grid, paging), cancellationToken);

    public Task<PagedWithImages<ReviewRecord>> ListAsync(long? userId, long? sellerId, long? productId, string? statuses, int? rating,
        string? search, PagedRequest paging, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[reviews].[usp_Review_List]", new
        {
            UserId = userId,
            SellerId = sellerId,
            ProductId = productId,
            Statuses = statuses,
            Rating = (byte?)rating,
            Search = search,
            paging.PageNumber,
            paging.PageSize,
            paging.SortBy,
            paging.SortDir,
        }, async grid => await ReadPageAsync<ReviewRecord>(grid, paging), cancellationToken);

    private static async Task<PagedWithImages<T>> ReadPageAsync<T>(SqlMapper.GridReader grid, PagedRequest paging)
    {
        var rows = (await grid.ReadAsync<T>()).AsList();
        var total = await grid.ReadSingleAsync<int>();
        var images = (await grid.ReadAsync<ReviewImageRecord>()).AsList();
        return new PagedWithImages<T>(new PagedResult<T>(rows, total, paging.PageNumber, paging.PageSize), images);
    }

    public async Task<IReadOnlyList<ReviewLinkRecord>> ListByOrderItemsAsync(long userId, IReadOnlyList<long> orderItemIds,
        CancellationToken cancellationToken = default) =>
        orderItemIds.Count == 0
            ? []
            : await sp.QueryAsync<ReviewLinkRecord>("[reviews].[usp_Review_ListByOrderItems]",
                new { UserId = userId, OrderItemIds = Tvp.IdList(orderItemIds) }, cancellationToken);

    public async Task<ReviewVoteRecord> SetVoteAsync(long reviewId, long userId, bool helpful, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<ReviewVoteRecord>("[reviews].[usp_ReviewVote_Set]",
            new { ReviewId = reviewId, UserId = userId, Helpful = helpful }, cancellationToken))!;

    public async Task<SellerRatingStatsRecord> SaveSellerRatingAsync(long sellerOrderId, long sellerId, long userId, byte rating, string? comment,
        CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<SellerRatingStatsRecord>("[reviews].[usp_SellerRating_Save]", new
        {
            SellerOrderId = sellerOrderId,
            SellerId = sellerId,
            UserId = userId,
            Rating = rating,
            Comment = comment,
        }, cancellationToken))!;

    public async Task<IReadOnlyList<SellerRatingRecord>> ListSellerRatingsAsync(long userId, IReadOnlyList<long> sellerOrderIds,
        CancellationToken cancellationToken = default) =>
        sellerOrderIds.Count == 0
            ? []
            : await sp.QueryAsync<SellerRatingRecord>("[reviews].[usp_SellerRating_ListBySellerOrders]",
                new { UserId = userId, SellerOrderIds = Tvp.IdList(sellerOrderIds) }, cancellationToken);

    public async Task<long> CreateQuestionAsync(long productId, long sellerId, long userId, string askerName, string productName, string? productSlug,
        string question, CancellationToken cancellationToken = default) =>
        await sp.QuerySingleOrDefaultAsync<long>("[reviews].[usp_Question_Create]", new
        {
            ProductId = productId,
            SellerId = sellerId,
            UserId = userId,
            AskerName = askerName,
            ProductName = productName,
            ProductSlug = productSlug,
            Question = question,
        }, cancellationToken);

    public Task<QuestionPage> ListPublicQuestionsAsync(long productId, PagedRequest paging, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[reviews].[usp_Question_ListPublic]", new
        {
            ProductId = productId,
            paging.PageNumber,
            paging.PageSize,
            paging.SortBy,
            paging.SortDir,
        }, async grid => await ReadQuestionsAsync(grid, paging), cancellationToken);

    public Task<QuestionPage> ListQuestionsAsync(long? sellerId, long? productId, bool unanswered, QuestionStatus? status, string? search,
        PagedRequest paging, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[reviews].[usp_Question_List]", new
        {
            SellerId = sellerId,
            ProductId = productId,
            Unanswered = unanswered,
            Status = (byte?)status,
            Search = search,
            paging.PageNumber,
            paging.PageSize,
            paging.SortBy,
            paging.SortDir,
        }, async grid => await ReadQuestionsAsync(grid, paging), cancellationToken);

    private static async Task<QuestionPage> ReadQuestionsAsync(SqlMapper.GridReader grid, PagedRequest paging)
    {
        var rows = (await grid.ReadAsync<QuestionRecord>()).AsList();
        var total = await grid.ReadSingleAsync<int>();
        var answers = (await grid.ReadAsync<AnswerRecord>()).AsList();
        return new QuestionPage(new PagedResult<QuestionRecord>(rows, total, paging.PageNumber, paging.PageSize), answers);
    }

    public Task SetQuestionStatusAsync(long questionId, QuestionStatus status, long byUserId, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[reviews].[usp_Question_SetStatus]",
            new { QuestionId = questionId, Status = (byte)status, ByUserId = byUserId }, cancellationToken);

    public async Task<AnswerCreatedRecord> CreateAnswerAsync(long questionId, long userId, long? sellerId, string authorName, string answer,
        CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<AnswerCreatedRecord>("[reviews].[usp_Answer_Create]", new
        {
            QuestionId = questionId,
            UserId = userId,
            SellerId = sellerId,
            AuthorName = authorName,
            Answer = answer,
        }, cancellationToken))!;

    public Task SetAnswerStatusAsync(long answerId, QuestionStatus status, long byUserId, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[reviews].[usp_Answer_SetStatus]",
            new { AnswerId = answerId, Status = (byte)status, ByUserId = byUserId }, cancellationToken);
}

internal sealed class ReviewOrderLookup(IStoredProcedureExecutor sp) : IReviewOrderLookup
{
    public Task<ReviewableItemRecord?> GetItemAsync(long orderItemId, long userId, CancellationToken cancellationToken = default) =>
        sp.QuerySingleOrDefaultAsync<ReviewableItemRecord>("[ordering].[usp_OrderItem_GetForReview]",
            new { OrderItemId = orderItemId, UserId = userId }, cancellationToken);

    public Task<IReadOnlyList<ReviewableItemRecord>> ListReviewableAsync(long userId, int top, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<ReviewableItemRecord>("[ordering].[usp_OrderItem_ListReviewable]", new { UserId = userId, Top = top }, cancellationToken);

    public Task<SellerOrderForRatingRecord?> GetSellerOrderAsync(string subOrderNumber, long userId, CancellationToken cancellationToken = default) =>
        sp.QuerySingleOrDefaultAsync<SellerOrderForRatingRecord>("[ordering].[usp_SellerOrder_GetForRating]",
            new { SubOrderNumber = subOrderNumber, UserId = userId }, cancellationToken);
}

internal sealed class RatingSummaryWriter(IStoredProcedureExecutor sp) : IRatingSummaryWriter
{
    public Task SetProductRatingAsync(long productId, decimal avgRating, int ratingCount, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[catalog].[usp_Product_SetRating]",
            new { ProductId = productId, AvgRating = avgRating, RatingCount = ratingCount }, cancellationToken);

    public Task SetSellerRatingAsync(long sellerId, decimal? rating, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[sellers].[usp_Seller_SetRating]", new { SellerId = sellerId, Rating = rating }, cancellationToken);
}
