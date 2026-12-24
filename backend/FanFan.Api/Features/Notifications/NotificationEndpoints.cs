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

        MapFeed(notifications);
        MapBroadcasts(notifications);
        MapPushSubscriptions(endpoints);
        return endpoints;
    }

    private static void MapFeed(RouteGroupBuilder notifications)
    {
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
            .WithName("ListUserNotifications")
            .WithSummary("List user notifications")
            .WithDescription(
                "Returns a paginated list of notifications for the authenticated user."
            );

        notifications
            .MapGet("/unread-count", async (NotificationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.UnreadCountAsync(ct))
            )
            .WithName("CountUnreadNotifications")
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
            .WithName("MarkAllNotificationsRead")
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
                        await InputModelBinder.BindAndValidateAsync<MarkNotificationsReadRequest>(
                            httpContext,
                            ct
                        );
                    await service.MarkReadAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<MarkNotificationsReadRequest>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("MarkNotificationsRead")
            .WithSummary("Mark specific notifications as read")
            .WithDescription("Marks the given notifications as read for the authenticated user.");

        notifications
            .MapPost("/test", async (NotificationService service, CancellationToken ct) =>
            {
                await service.SendTestAsync(ct);
                return TypedResults.NoContent();
            })
            .Produces(StatusCodes.Status204NoContent)
            .WithName("SendTestNotification")
            .WithContract(NotificationsResponses.SendTestNotification)
            .WithSummary("Send test notification")
            .WithDescription(
                "Creates a test notification for the authenticated user and sends it through all connected channels."
            );
    }

    private static void MapBroadcasts(RouteGroupBuilder notifications)
    {
        notifications
            .MapPost(
                "/broadcasts",
                async (HttpContext httpContext, BroadcastService service, CancellationToken ct) =>
                {
                    var input = await InputModelBinder.BindAndValidateAsync<SendBroadcastRequest>(
                        httpContext,
                        ct
                    );
                    return TypedResults.Ok(await service.SendBroadcastAsync(input, ct));
                }
            )
            .RequireAuthorization(AuthorizationPolicies.NotificationsSend)
            .Accepts<SendBroadcastRequest>("application/json")
            .WithName("SendBroadcast")
            .WithContract(NotificationsResponses.SendBroadcast)
            .WithSummary("Send broadcast notification")
            .WithDescription("Creates a new mailing broadcast for specified user roles.");

        notifications
            .MapGet(
                "/broadcasts",
                async (
                    BroadcastService service,
                    int limit = 10,
                    string? cursor = null,
                    CancellationToken ct = default
                ) => TypedResults.Ok(await service.ListBroadcastsAsync(limit, cursor, ct))
            )
            .RequireAuthorization(AuthorizationPolicies.NotificationsSend)
            .WithName("ListBroadcasts")
            .WithSummary("List broadcasts")
            .WithDescription("Returns organizer broadcasts newest-first, paginated.");

        notifications
            .MapPost(
                "/broadcasts/{mailingId}/cancel",
                async (Guid mailingId, BroadcastService service, CancellationToken ct) =>
                {
                    await service.CancelMailingAsync(mailingId, ct);
                    return TypedResults.NoContent();
                }
            )
            .RequireAuthorization(AuthorizationPolicies.NotificationsSend)
            .Produces(StatusCodes.Status204NoContent)
            .WithName("CancelBroadcast")
            .WithContract(NotificationsResponses.CancelBroadcast)
            .WithSummary("Cancel a mailing")
            .WithDescription("Cancels a mailing and deletes its stored notifications.");
    }

    private static void MapPushSubscriptions(IEndpointRouteBuilder endpoints)
    {
        var push = endpoints
            .MapGroup("/push-subscriptions")
            .WithTags("Push")
            .RequireAuthorization();

        push.MapPost(
                "",
                async (
                    HttpContext httpContext,
                    PushSubscriptionService service,
                    CancellationToken ct
                ) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<CreatePushSubscriptionRequest>(
                            httpContext,
                            ct
                        );
                    await service.CreatePushSubscriptionAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<CreatePushSubscriptionRequest>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("CreatePushSubscription")
            .WithContract(NotificationsResponses.CreatePushSubscription)
            .WithSummary("Subscribe to push notifications")
            .WithDescription(
                "Registers a push subscription endpoint for the authenticated user's device."
            );

        push.MapPost(
                "/lookup",
                async (
                    HttpContext httpContext,
                    PushSubscriptionService service,
                    CancellationToken ct
                ) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<CheckPushSubscriptionRequest>(
                            httpContext,
                            ct
                        );
                    return TypedResults.Ok(await service.CheckPushSubscriptionAsync(input, ct));
                }
            )
            .Accepts<CheckPushSubscriptionRequest>("application/json")
            .WithName("CheckPushSubscription")
            .WithSummary("Check push subscription")
            .WithDescription(
                "Reports whether the given endpoint is registered for the authenticated user."
            );

        push.MapPost(
                "/remove",
                async (
                    HttpContext httpContext,
                    PushSubscriptionService service,
                    CancellationToken ct
                ) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<DeletePushSubscriptionRequest>(
                            httpContext,
                            ct
                        );
                    await service.DeletePushSubscriptionAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<DeletePushSubscriptionRequest>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("DeletePushSubscription")
            .WithContract(NotificationsResponses.DeletePushSubscription)
            .WithSummary("Unsubscribe from push notifications")
            .WithDescription("Removes a push subscription endpoint for the authenticated user.");
    }
}
