SET NOCOUNT ON;
DECLARE @U BIGINT = (SELECT TOP 1 Id FROM [identity].[Users] ORDER BY Id);
DECLARE @A BIGINT = @U; -- stands in for an admin
DECLARE @att [support].[TicketAttachmentTvp];
INSERT @att VALUES (N'tickets/u1/a.jpg', N'photo.jpg', 'image/jpeg', 1234, 1);
DECLARE @r TABLE (TicketId BIGINT, TicketNumber VARCHAR(16), MessageId BIGINT);
INSERT @r EXEC [support].[usp_Ticket_Create] @UserId=@U, @RequesterType=1, @RequesterName=N'Test Buyer', @RequesterMobile='+919999999999',
  @Category='order', @Subject=N'Where is my parcel', @Body=N'It is late', @Attachments=@att;
SELECT * FROM @r;
DECLARE @T BIGINT = (SELECT TicketId FROM @r), @N VARCHAR(16) = (SELECT TicketNumber FROM @r);
DECLARE @empty [support].[TicketAttachmentTvp];
PRINT 'agent reply (default -> 3)';
EXEC [support].[usp_Ticket_AddMessage] @TicketId=@T, @AuthorUserId=@A, @AuthorRole=2, @AuthorName=N'Asha', @Body=N'Checking', @Attachments=@empty;
PRINT 'internal note';
EXEC [support].[usp_Ticket_AddMessage] @TicketId=@T, @AuthorUserId=@A, @AuthorRole=2, @AuthorName=N'Asha', @Body=N'courier delay', @IsInternal=1, @Attachments=@empty;
PRINT 'requester reply (3 -> 1)';
EXEC [support].[usp_Ticket_AddMessage] @TicketId=@T, @AuthorUserId=@U, @AuthorRole=1, @AuthorName=N'Test Buyer', @Body=N'ok', @UserId=@U, @RequesterType=1, @Attachments=@empty;
PRINT 'wrong requester -> 65404';
BEGIN TRY EXEC [support].[usp_Ticket_AddMessage] @TicketId=@T, @AuthorUserId=@U, @AuthorRole=1, @Body=N'x', @UserId=-1, @RequesterType=1, @Attachments=@empty; END TRY BEGIN CATCH PRINT CONCAT(ERROR_NUMBER(), ' ', ERROR_MESSAGE()); END CATCH
PRINT 'update assign + priority + resolve';
EXEC [support].[usp_Ticket_Update] @TicketId=@T, @ByUserId=@A, @ByName=N'Asha', @Status=4, @Priority=3, @AssignToUserId=@A, @AssignToName=N'Asha';
PRINT 'noop update';
EXEC [support].[usp_Ticket_Update] @TicketId=@T, @ByUserId=@A, @Status=4;
PRINT 'requester view (no internal)';
EXEC [support].[usp_Ticket_Get] @TicketNumber=@N, @UserId=@U, @RequesterType=1, @IncludeInternal=0;
PRINT 'admin list + counts';
EXEC [support].[usp_Ticket_List] @Statuses='4', @Search=N'parcel', @AssignedToUserId=@A;
EXEC [support].[usp_Ticket_StatusCounts] @AssignedToUserId=@A;
PRINT 'attachment visible to requester';
EXEC [support].[usp_TicketAttachment_Get] @TicketNumber=@N, @AttachmentId=1, @UserId=@U, @RequesterType=1;
PRINT 'auto close';
EXEC [support].[usp_Ticket_CloseResolved] @ResolvedBefore='2999-01-01';
PRINT 'reply on closed -> 65409';
BEGIN TRY EXEC [support].[usp_Ticket_AddMessage] @TicketId=@T, @AuthorUserId=@U, @AuthorRole=1, @Body=N'x', @UserId=@U, @RequesterType=1, @Attachments=@empty; END TRY BEGIN CATCH PRINT CONCAT(ERROR_NUMBER(), ' ', ERROR_MESSAGE()); END CATCH
PRINT 'update closed -> 65409';
BEGIN TRY EXEC [support].[usp_Ticket_Update] @TicketId=@T, @ByUserId=@A, @Status=1; END TRY BEGIN CATCH PRINT CONCAT(ERROR_NUMBER(), ' ', ERROR_MESSAGE()); END CATCH
PRINT 'open limit';
DECLARE @i INT = 0;
BEGIN TRY
WHILE @i < 11 BEGIN EXEC [support].[usp_Ticket_Create] @UserId=@U, @RequesterType=1, @RequesterName=N'B', @Category='other', @Subject=N's', @Body=N'b', @Attachments=@empty, @MaxOpen=3; SET @i += 1; END
END TRY BEGIN CATCH PRINT CONCAT('after ', @i, ': ', ERROR_NUMBER(), ' ', ERROR_MESSAGE()); END CATCH
SELECT TicketNumber, Status, MessageCount, LastReplyBy, FirstResponseAt, ResolvedAt, ClosedAt FROM support.Tickets;
SELECT TicketId, AuthorRole, IsInternal, LEFT(Body,60) Body FROM support.TicketMessages ORDER BY Id;
