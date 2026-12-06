using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Common;
using Viento.Models.Reviews;
using Viento.Services.Reviews;

namespace Viento.API.Controllers.V1.Admin;

/// <summary>Review moderation. Needs reviews.manage (sign in again after running Phase6_Deploy.sql).</summary>
[Route(ApiRoutes.V1 + "/admin/reviews")]
[Authorize(Policy = Policies.ReviewsManage)]
public sealed class AdminReviewsController(ICurrentUser currentUser, IReviewService reviews) : ApiControllerBase
{
    /// <summary>The queue: status=pending (oldest first with sortDir=asc). Also published, rejected, hidden; rating, productId, search.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<ReviewResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] ReviewListQuery query, CancellationToken cancellationToken) =>
        Ok(await reviews.ListAllAsync(query, cancellationToken));

    /// <summary>Publishes the review (from pending, rejected or hidden). The reviewer and the seller are told.</summary>
    [HttpPost("{reviewId:long}/publish")]
    [ProducesResponseType<ReviewResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Publish(long reviewId, CancellationToken cancellationToken) =>
        FromResult(await reviews.PublishAsync(currentUser.RequiredUserId, reviewId, cancellationToken));

    /// <summary>Rejects a pending review. Example: { "reason": "Reviews must be about the product, not the delivery." }</summary>
    [HttpPost("{reviewId:long}/reject")]
    [ProducesResponseType<ReviewResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Reject(long reviewId, [FromBody] ModerateReviewRequest request, CancellationToken cancellationToken) =>
        FromResult(await reviews.RejectAsync(currentUser.RequiredUserId, reviewId, request, cancellationToken));

    /// <summary>Takes a published review down (it can be published again later).</summary>
    [HttpPost("{reviewId:long}/hide")]
    [ProducesResponseType<ReviewResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Hide(long reviewId, [FromBody] ModerateReviewRequest request, CancellationToken cancellationToken) =>
        FromResult(await reviews.HideAsync(currentUser.RequiredUserId, reviewId, request, cancellationToken));
}

/// <summary>Product questions and answers: hide, re-publish and answer as VIENTO. Needs reviews.manage.</summary>
[Route(ApiRoutes.V1 + "/admin/questions")]
[Authorize(Policy = Policies.ReviewsManage)]
public sealed class AdminQuestionsController(ICurrentUser currentUser, IReviewService reviews) : ApiControllerBase
{
    /// <summary>Filters: status (published, hidden), unanswered, productId, search.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<QuestionResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] QuestionListQuery query, CancellationToken cancellationToken) =>
        Ok(await reviews.ListAllQuestionsAsync(query, cancellationToken));

    [HttpPost("{questionId:long}/hide")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Hide(long questionId, CancellationToken cancellationToken) =>
        FromResult(await reviews.SetQuestionStatusAsync(currentUser.RequiredUserId, questionId, QuestionStatus.Hidden, cancellationToken));

    [HttpPost("{questionId:long}/unhide")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Unhide(long questionId, CancellationToken cancellationToken) =>
        FromResult(await reviews.SetQuestionStatusAsync(currentUser.RequiredUserId, questionId, QuestionStatus.Published, cancellationToken));

    /// <summary>Answers as VIENTO. Example: { "answer": "Yes, it ships with a 1-year warranty." }</summary>
    [HttpPost("{questionId:long}/answers")]
    [ProducesResponseType<QuestionResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Answer(long questionId, [FromBody] AnswerQuestionRequest request, CancellationToken cancellationToken) =>
        FromResult(await reviews.AnswerAsAdminAsync(currentUser.RequiredUserId, questionId, request, cancellationToken));

    [HttpPost("answers/{answerId:long}/hide")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> HideAnswer(long answerId, CancellationToken cancellationToken) =>
        FromResult(await reviews.SetAnswerStatusAsync(currentUser.RequiredUserId, answerId, QuestionStatus.Hidden, cancellationToken));

    [HttpPost("answers/{answerId:long}/unhide")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> UnhideAnswer(long answerId, CancellationToken cancellationToken) =>
        FromResult(await reviews.SetAnswerStatusAsync(currentUser.RequiredUserId, answerId, QuestionStatus.Published, cancellationToken));
}
