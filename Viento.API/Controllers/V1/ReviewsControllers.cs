using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Common;
using Viento.Models.Reviews;
using Viento.Services.Reviews;
using Viento.Services.Sellers;

namespace Viento.API.Controllers.V1;

/// <summary>
/// Product page reviews, rating summary and questions (public), plus helpful votes and asking a question (signed in).
/// Products are addressed by id here (the product page has it from GET products/{slug}).
/// </summary>
[Route(ApiRoutes.V1)]
public sealed class ProductReviewsController(ICurrentUser currentUser, IReviewService reviews) : ApiControllerBase
{
    /// <summary>Average, count and the 5-to-1 star distribution of the published reviews.</summary>
    [HttpGet("products/{productId:long}/reviews/summary")]
    [AllowAnonymous]
    [ProducesResponseType<ReviewSummaryResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Summary(long productId, CancellationToken cancellationToken) =>
        Ok(await reviews.GetSummaryAsync(productId, cancellationToken));

    /// <summary>Published reviews. sortBy: recent (default), helpful, rating_high, rating_low. Filters: rating (1-5), withPhotos.</summary>
    [HttpGet("products/{productId:long}/reviews")]
    [AllowAnonymous]
    [ProducesResponseType<PagedResult<PublicReviewResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Reviews(long productId, [FromQuery] PublicReviewQuery query, CancellationToken cancellationToken) =>
        Ok(await reviews.ListPublicAsync(productId, currentUser.UserId, query, cancellationToken));

    /// <summary>Published questions with their answers (answered first).</summary>
    [HttpGet("products/{productId:long}/questions")]
    [AllowAnonymous]
    [ProducesResponseType<PagedResult<QuestionResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Questions(long productId, [FromQuery] PagedRequest query, CancellationToken cancellationToken) =>
        Ok(await reviews.ListPublicQuestionsAsync(productId, query, cancellationToken));

    /// <summary>Asks the seller a question about a product. Example: { "question": "Is the cover machine washable?" }</summary>
    [HttpPost("products/{productId:long}/questions")]
    [Authorize(Policy = Policies.Customer)]
    [ProducesResponseType<QuestionResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Ask(long productId, [FromBody] AskQuestionRequest request, CancellationToken cancellationToken) =>
        FromResult(await reviews.AskAsync(currentUser.RequiredUserId, productId, request, cancellationToken));

    /// <summary>Marks a review as helpful ({ "helpful": true }) or removes the mark ({ "helpful": false }). Not on your own review.</summary>
    [HttpPost("reviews/{reviewId:long}/vote")]
    [Authorize]
    [ProducesResponseType<ReviewVoteResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Vote(long reviewId, [FromBody] ReviewVoteRequest request, CancellationToken cancellationToken) =>
        FromResult(await reviews.VoteAsync(currentUser.RequiredUserId, reviewId, request.Helpful, cancellationToken));
}

/// <summary>
/// The signed-in customer's reviews. Only delivered items can be reviewed (one review per order line). New and edited
/// reviews are checked by VIENTO before they appear on the product page.
/// </summary>
[Route(ApiRoutes.V1 + "/me")]
[Authorize(Policy = Policies.Customer)]
public sealed class MeReviewsController(ICurrentUser currentUser, IReviewService reviews) : ApiControllerBase
{
    private const long MaxPhotoRequestBytes = 6 * 1024 * 1024;

    /// <summary>My reviews, newest first. status: pending, published, rejected, hidden.</summary>
    [HttpGet("reviews")]
    [ProducesResponseType<PagedResult<ReviewResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] ReviewListQuery query, CancellationToken cancellationToken) =>
        Ok(await reviews.ListMineAsync(currentUser.RequiredUserId, query, cancellationToken));

    /// <summary>Delivered items not reviewed yet, and the delivered seller orders to rate (with the rating once given).</summary>
    [HttpGet("reviews/pending")]
    [ProducesResponseType<PendingReviewsResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Pending(CancellationToken cancellationToken) =>
        Ok(await reviews.GetPendingAsync(currentUser.RequiredUserId, cancellationToken));

    [HttpGet("reviews/{reviewId:long}")]
    [ProducesResponseType<ReviewResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(long reviewId, CancellationToken cancellationToken) =>
        FromResult(await reviews.GetMineAsync(currentUser.RequiredUserId, reviewId, cancellationToken));

    /// <summary>Example: { "orderItemId": 12, "rating": 5, "title": "Lovely", "body": "Great colour", "imageKeys": ["reviews/u3/2026/12/ab.jpg"] }</summary>
    [HttpPost("reviews")]
    [ProducesResponseType<ReviewResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Create([FromBody] SaveReviewRequest request, CancellationToken cancellationToken) =>
        FromResult(await reviews.CreateAsync(currentUser.RequiredUserId, request, cancellationToken));

    /// <summary>Edits the review (it is checked again before it reappears). Send every photo key to keep.</summary>
    [HttpPut("reviews/{reviewId:long}")]
    [ProducesResponseType<ReviewResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(long reviewId, [FromBody] SaveReviewRequest request, CancellationToken cancellationToken) =>
        FromResult(await reviews.UpdateAsync(currentUser.RequiredUserId, reviewId, request, cancellationToken));

    [HttpDelete("reviews/{reviewId:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(long reviewId, CancellationToken cancellationToken) =>
        FromResult(await reviews.DeleteAsync(currentUser.RequiredUserId, reviewId, cancellationToken));

    /// <summary>Uploads a review photo (JPG, PNG or WebP, up to 5 MB). Send the key in imageKeys.</summary>
    [HttpPost("reviews/images")]
    [RequestSizeLimit(MaxPhotoRequestBytes)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<ReviewPhotoUploadResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UploadPhoto(IFormFile file, CancellationToken cancellationToken)
    {
        await using var stream = file.OpenReadStream();
        return FromResult(await reviews.UploadImageAsync(currentUser.RequiredUserId, new UploadedFile(stream, file.FileName, file.Length), cancellationToken));
    }

    /// <summary>Rates the seller of a delivered sub-order (1-5). Example: { "rating": 5, "comment": "Well packed" }</summary>
    [HttpPut("orders/{subOrderNumber}/seller-rating")]
    [ProducesResponseType<SellerRatingResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RateSeller(string subOrderNumber, [FromBody] SellerRatingRequest request, CancellationToken cancellationToken) =>
        FromResult(await reviews.RateSellerAsync(currentUser.RequiredUserId, subOrderNumber, request, cancellationToken));
}
