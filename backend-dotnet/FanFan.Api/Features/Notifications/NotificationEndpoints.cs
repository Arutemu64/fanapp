using FanFan.Api.Common;

namespace FanFan.Api.Features.Notifications;

public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotificationEndpoints(
        this IEndpointRouteBuilder endpoints
    )
    {
        var notifications = endpoints
            .MapGroup("/notifications")
            .WithTags("Notifications")
            .RequireAuthorization();

        notifications
            .MapGet(
                "",
                async (
                    NotificationService service,
                    int limit = 10,
                    string? cursor = null,
                    CancellationToken ct = default
                ) => TypedResults.Ok(await service.ListAsync(limit, cursor, ct))
            )
            .WithName("list_user_notifications")
            .WithSummary("List user notifications")
            .WithDescription(
                "Returns a paginated list of notifications for the authenticated user."
            );

        notifications
            .MapGet("/unread-count", async (NotificationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.UnreadCountAsync(ct))
            )
            .WithName("count_unread_notifications")
            .WithSummary("Count unread notifications")
            .WithDescription(
                "Returns the total number of unread notifications for the authenticated user."
            );

        notifications
            .MapPost("/mark-all-read", async (NotificationService service, CancellationToken ct) =>
            {
                await service.MarkAllReadAsync(ct);
                return TypedResults.NoContent();
            })
            .Produces(StatusCodes.Status204NoContent)
            .WithName("mark_all_notifications_read")
            .WithSummary("Mark all notifications as read")
            .WithDescription("Marks all unread notifications for the authenticated user as read.");

        notifications
            .MapPost(
                "/mark-read",
                async (
                    HttpContext httpContext,
                    NotificationService service,
                    CancellationToken ct
                ) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<MarkNotificationsReadInput>(
                            httpContext,
                            ct
                        );
                    await service.MarkReadAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<MarkNotificationsReadInput>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("mark_notifications_read")
            .WithSummary("Mark specific notifications as read")
            .WithDescription("Marks the given notifications as read for the authenticated user.");

        notifications
            .MapPost("/test", async (NotificationService service, CancellationToken ct) =>
            {
                await service.SendTestAsync(ct);
                return TypedResults.NoContent();
            })
            .Produces(StatusCodes.Status204NoContent)
            .WithName("send_test_notification")
            .WithContract(NotificationsResponses.SendTestNotification)
            .WithSummary("Send test notification")
            .WithDescription(
                "Creates a test notification for the authenticated user and sends it through all connected channels."
            );

        notifications
            .MapPost(
                "/broadcasts",
                async (
                    HttpContext httpContext,
                    NotificationService service,
                    CancellationToken ct
                ) =>
                {
                    var input = await InputModelBinder.BindAndValidateAsync<SendBroadcastInput>(
                        httpContext,
                        ct
                    );
                    return TypedResults.Ok(await service.SendBroadcastAsync(input, ct));
                }
            )
            .RequireAuthorization(AuthorizationPolicies.NotificationsSend)
            .Accepts<SendBroadcastInput>("application/json")
            .WithName("send_broadcast")
            .WithContract(NotificationsResponses.SendBroadcast)
            .WithSummary("Send broadcast notification")
            .WithDescription("Creates a new mailing broadcast for specified user roles.");

        notifications
            .MapGet(
                "/broadcasts",
                async (
                    NotificationService service,
                    int limit = 10,
                    string? cursor = null,
                    CancellationToken ct = default
                ) => TypedResults.Ok(await service.ListBroadcastsAsync(limit, cursor, ct))
            )
            .RequireAuthorization(AuthorizationPolicies.NotificationsSend)
            .WithName("list_broadcasts")
            .WithSummary("List broadcasts")
            .WithDescription("Returns organizer broadcasts newest-first, paginated.");

        notifications
            .MapPost(
                "/broadcasts/{mailing_id}/cancel",
                async (Guid mailing_id, NotificationService service, CancellationToken ct) =>
                {
                    await service.CancelMailingAsync(mailing_id, ct);
                    return TypedResults.NoContent();
                }
            )
            .RequireAuthorization(AuthorizationPolicies.NotificationsSend)
            .Produces(StatusCodes.Status204NoContent)
            .WithName("cancel_broadcast")
            .WithContract(NotificationsResponses.CancelBroadcast)
            .WithSummary("Cancel a mailing")
            .WithDescription("Cancels a mailing and deletes its stored notifications.");

        var push = endpoints
            .MapGroup("/push-subscriptions")
            .WithTags("Push")
            .RequireAuthorization();

        push.MapPost(
                "",
                async (
                    HttpContext httpContext,
                    NotificationService service,
                    CancellationToken ct
                ) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<CreatePushSubscriptionInput>(
                            httpContext,
                            ct
                        );
                    await service.CreatePushSubscriptionAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<CreatePushSubscriptionInput>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("create_push_subscription")
            .WithContract(NotificationsResponses.CreatePushSubscription)
            .WithSummary("Subscribe to push notifications")
            .WithDescription(
                "Registers a push subscription endpoint for the authenticated user's device."
            );

        push.MapPost(
                "/lookup",
                async (
                    HttpContext httpContext,
                    NotificationService service,
                    CancellationToken ct
                ) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<CheckPushSubscriptionInput>(
                            httpContext,
                            ct
                        );
                    return TypedResults.Ok(await service.CheckPushSubscriptionAsync(input, ct));
                }
            )
            .Accepts<CheckPushSubscriptionInput>("application/json")
            .WithName("check_push_subscription")
            .WithSummary("Check push subscription")
            .WithDescription(
                "Reports whether the given endpoint is registered for the authenticated user."
            );

        push.MapPost(
                "/remove",
                async (
                    HttpContext httpContext,
                    NotificationService service,
                    CancellationToken ct
                ) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<DeletePushSubscriptionInput>(
                            httpContext,
                            ct
                        );
                    await service.DeletePushSubscriptionAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<DeletePushSubscriptionInput>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("delete_push_subscription")
            .WithContract(NotificationsResponses.DeletePushSubscription)
            .WithSummary("Unsubscribe from push notifications")
            .WithDescription("Removes a push subscription endpoint for the authenticated user.");

        return endpoints;
    }
}
