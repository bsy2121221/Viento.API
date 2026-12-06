using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Common;
using Viento.Models.Reviews;
using Viento.Services.Reviews;

namespace Viento.API.Controllers.V1.Sellers;

/// <summary>Reviews of the seller's products (published and hidden) and customer questions to answer.</summary>
[Route(ApiRoutes.V1 + "/seller")]
[Authorize(Policy = Policies.ApprovedSeller)]
public sealed class SellerReviewsController(ICurrentUser currentUser, IReviewService reviews) : ApiControllerBase
{
    /// <summary>Filters: status (published, hidden), rating, productId, search. sortBy: createdAt, rating, helpful.</summary>
    [HttpGet("reviews")]
    [ProducesResponseType<PagedResult<ReviewResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Reviews([FromQuery] ReviewListQuery query, CancellationToken cancellationToken) =>
        FromResult(await reviews.ListForSellerAsync(currentUser.RequiredUserId, query, cancellationToken));

    /// <summary>Questions on your products. unanswered=true lists the ones still waiting for an answer.</summary>
    [HttpGet("questions")]
    [ProducesResponseType<PagedResult<QuestionResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Questions([FromQuery] QuestionListQuery query, CancellationToken cancellationToken) =>
        FromResult(await reviews.ListSellerQuestionsAsync(currentUser.RequiredUserId, query, cancellationToken));

    /// <summary>Answers a question (shown with your store name). Example: { "answer": "Yes, on a gentle cycle." }</summary>
    [HttpPost("questions/{questionId:long}/answers")]
    [ProducesResponseType<QuestionResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Answer(long questionId, [FromBody] AnswerQuestionRequest request, CancellationToken cancellationToken) =>
        FromResult(await reviews.AnswerAsSellerAsync(currentUser.RequiredUserId, questionId, request, cancellationToken));
}
