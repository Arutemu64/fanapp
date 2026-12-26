namespace FanFan.Api.Common;

public static class ErrorCodes
{
    public const string AccessDenied = "ACCESS_DENIED";
    public const string AlreadyVotedInThisNomination = "ALREADY_VOTED_IN_THIS_NOMINATION";
    public const string AppSettingsNotFound = "APP_SETTINGS_NOT_FOUND";
    public const string AuthenticationError = "AUTHENTICATION_ERROR";
    public const string CannotAwardSelf = "CANNOT_AWARD_SELF";
    public const string CannotChangeOwnAccess = "CANNOT_CHANGE_OWN_ACCESS";
    public const string CannotRemoveLastSignInMethod = "CANNOT_REMOVE_LAST_SIGN_IN_METHOD";
    public const string CaptchaVerificationFailed = "CAPTCHA_VERIFICATION_FAILED";
    public const string CurrentEventNotAllowed = "CURRENT_EVENT_NOT_ALLOWED";
    public const string EmailAlreadyExists = "EMAIL_ALREADY_EXISTS";
    public const string EmailCodeRequestTooFast = "EMAIL_CODE_REQUEST_TOO_FAST";
    public const string EmailDeliveryFailed = "EMAIL_DELIVERY_FAILED";
    public const string EventNotFound = "EVENT_NOT_FOUND";
    public const string FeedbackAlreadyExists = "FEEDBACK_ALREADY_EXISTS";
    public const string HttpError = "HTTP_ERROR";
    public const string IncorrectPassword = "INCORRECT_PASSWORD";
    public const string InternalError = "INTERNAL_ERROR";
    public const string InvalidCredentials = "INVALID_CREDENTIALS";
    public const string InvalidEmail = "INVALID_EMAIL";
    public const string InvalidFestivalTimeRange = "INVALID_FESTIVAL_TIME_RANGE";
    public const string InvalidOtpCode = "INVALID_OTP_CODE";
    public const string InvalidPageCursor = "INVALID_PAGE_CURSOR";
    public const string InvalidScheduleFile = "INVALID_SCHEDULE_FILE";
    public const string InvalidTcloudEventId = "INVALID_TCLOUD_EVENT_ID";
    public const string InvalidTelegramAuthPayload = "INVALID_TELEGRAM_AUTH_PAYLOAD";
    public const string InvalidVotingTimeRange = "INVALID_VOTING_TIME_RANGE";
    public const string LinkInitiatorMismatch = "LINK_INITIATOR_MISMATCH";
    public const string MailingAlreadyExists = "MAILING_ALREADY_EXISTS";
    public const string MailingCancelled = "MAILING_CANCELLED";
    public const string MailingNotFound = "MAILING_NOT_FOUND";
    public const string NominationNotFound = "NOMINATION_NOT_FOUND";
    public const string NominationNotVotable = "NOMINATION_NOT_VOTABLE";
    public const string NotificationsCheckTooFast = "NOTIFICATIONS_CHECK_TOO_FAST";
    public const string OutdatedScheduleChange = "OUTDATED_SCHEDULE_CHANGE";
    public const string ParticipantNotFound = "PARTICIPANT_NOT_FOUND";
    public const string PermissionNotAssignable = "PERMISSION_NOT_ASSIGNABLE";
    public const string PushSubscriptionAlreadyExists = "PUSH_SUBSCRIPTION_ALREADY_EXISTS";
    public const string PushSubscriptionNotFound = "PUSH_SUBSCRIPTION_NOT_FOUND";
    public const string QuestAwardAlreadyCancelled = "QUEST_AWARD_ALREADY_CANCELLED";
    public const string QuestAwardAlreadyExists = "QUEST_AWARD_ALREADY_EXISTS";
    public const string QuestAwardAmountOutOfRange = "QUEST_AWARD_AMOUNT_OUT_OF_RANGE";
    public const string QuestAwardCancelWindowExpired = "QUEST_AWARD_CANCEL_WINDOW_EXPIRED";
    public const string QuestAwardNotFound = "QUEST_AWARD_NOT_FOUND";
    public const string QuestDisabled = "QUEST_DISABLED";
    public const string ReauthenticationRequired = "REAUTHENTICATION_REQUIRED";
    public const string WeakPassword = "WEAK_PASSWORD";
    public const string SameEventsAreNotAllowed = "SAME_EVENTS_ARE_NOT_ALLOWED";
    public const string ScheduleChangeNotFound = "SCHEDULE_CHANGE_NOT_FOUND";
    public const string ScheduleEditTooFast = "SCHEDULE_EDIT_TOO_FAST";
    public const string SkippedEventNotAllowed = "SKIPPED_EVENT_NOT_ALLOWED";
    public const string SocialAccountLinkedToAnotherUser = "SOCIAL_ACCOUNT_LINKED_TO_ANOTHER_USER";
    public const string SocialAccountNotLinked = "SOCIAL_ACCOUNT_NOT_LINKED";
    public const string SubscriptionAlreadyExists = "SUBSCRIPTION_ALREADY_EXISTS";
    public const string SubscriptionNotFound = "SUBSCRIPTION_NOT_FOUND";
    public const string SyncAlreadyRunning = "SYNC_ALREADY_RUNNING";
    public const string TelegramBotBlocked = "TELEGRAM_BOT_BLOCKED";
    public const string TestNotificationTooFast = "TEST_NOTIFICATION_TOO_FAST";
    public const string SyncRequestConflict = "SYNC_REQUEST_CONFLICT";
    public const string SyncRunNotFound = "SYNC_RUN_NOT_FOUND";
    public const string SyncUnavailable = "SYNC_UNAVAILABLE";
    public const string TicketAlreadyUsed = "TICKET_ALREADY_USED";
    public const string TicketBatchAlreadyExists = "TICKET_BATCH_ALREADY_EXISTS";
    public const string TicketNotFound = "TICKET_NOT_FOUND";
    public const string TicketNotLinked = "TICKET_NOT_LINKED";
    public const string TicketRevoked = "TICKET_REVOKED";
    public const string TooManyAttempts = "TOO_MANY_ATTEMPTS";
    public const string TooManyLoginAttempts = "TOO_MANY_LOGIN_ATTEMPTS";
    public const string TooManyLoginCodeRequests = "TOO_MANY_LOGIN_CODE_REQUESTS";
    public const string TooManyOtpAttempts = "TOO_MANY_OTP_ATTEMPTS";
    public const string UsernameAlreadyTaken = "USERNAME_ALREADY_TAKEN";
    public const string UsernameProfanity = "USERNAME_PROFANITY";
    public const string UserAlreadyExists = "USER_ALREADY_EXISTS";
    public const string UserAlreadyHasProviderLinked = "USER_ALREADY_HAS_PROVIDER_LINKED";
    public const string UserAlreadyHasTicketLinked = "USER_ALREADY_HAS_TICKET_LINKED";
    public const string UserHasNoEmail = "USER_HAS_NO_EMAIL";
    public const string UserNotAuthenticated = "USER_NOT_AUTHENTICATED";
    public const string UserNotFound = "USER_NOT_FOUND";
    public const string ValidationError = "VALIDATION_ERROR";
    public const string VkMessagesNotAllowed = "VK_MESSAGES_NOT_ALLOWED";
    public const string VoteNotFound = "VOTE_NOT_FOUND";
    public const string VotingDisabled = "VOTING_DISABLED";
    public const string VotingTicketRequired = "VOTING_TICKET_REQUIRED";

    /// <summary>
    /// Closed set of client-facing error codes published on ProblemDetails.code in OpenAPI.
    /// Kept in sorted order to match shared/openapi/openapi.json.
    /// </summary>
    public static readonly IReadOnlyList<string> ClientFacing =
    [
        "ACCESS_DENIED",
        "ALREADY_VOTED_IN_THIS_NOMINATION",
        "APP_SETTINGS_NOT_FOUND",
        "AUTHENTICATION_ERROR",
        "CANNOT_AWARD_SELF",
        "CANNOT_CHANGE_OWN_ACCESS",
        "CANNOT_REMOVE_LAST_SIGN_IN_METHOD",
        "CAPTCHA_VERIFICATION_FAILED",
        CurrentEventNotAllowed,
        "EMAIL_ALREADY_EXISTS",
        "EMAIL_CODE_REQUEST_TOO_FAST",
        "EMAIL_DELIVERY_FAILED",
        EventNotFound,
        FeedbackAlreadyExists,
        "HTTP_ERROR",
        "INCORRECT_PASSWORD",
        "INTERNAL_ERROR",
        "INVALID_CREDENTIALS",
        "INVALID_EMAIL",
        "INVALID_FESTIVAL_TIME_RANGE",
        "INVALID_OTP_CODE",
        InvalidPageCursor,
        InvalidScheduleFile,
        "INVALID_TCLOUD_EVENT_ID",
        "INVALID_TELEGRAM_AUTH_PAYLOAD",
        "INVALID_VOTING_TIME_RANGE",
        "LINK_INITIATOR_MISMATCH",
        "MAILING_ALREADY_EXISTS",
        "MAILING_CANCELLED",
        "MAILING_NOT_FOUND",
        "NOMINATION_NOT_FOUND",
        "NOMINATION_NOT_VOTABLE",
        "NOTIFICATIONS_CHECK_TOO_FAST",
        OutdatedScheduleChange,
        "PARTICIPANT_NOT_FOUND",
        "PERMISSION_NOT_ASSIGNABLE",
        "PUSH_SUBSCRIPTION_ALREADY_EXISTS",
        "PUSH_SUBSCRIPTION_NOT_FOUND",
        "QUEST_AWARD_ALREADY_CANCELLED",
        "QUEST_AWARD_ALREADY_EXISTS",
        "QUEST_AWARD_AMOUNT_OUT_OF_RANGE",
        "QUEST_AWARD_CANCEL_WINDOW_EXPIRED",
        "QUEST_AWARD_NOT_FOUND",
        "QUEST_DISABLED",
        ReauthenticationRequired,
        SameEventsAreNotAllowed,
        ScheduleChangeNotFound,
        ScheduleEditTooFast,
        SkippedEventNotAllowed,
        "SOCIAL_ACCOUNT_LINKED_TO_ANOTHER_USER",
        "SOCIAL_ACCOUNT_NOT_LINKED",
        SubscriptionAlreadyExists,
        SubscriptionNotFound,
        SyncAlreadyRunning,
        SyncRequestConflict,
        SyncRunNotFound,
        SyncUnavailable,
        "TELEGRAM_BOT_BLOCKED",
        "TEST_NOTIFICATION_TOO_FAST",
        "TICKET_ALREADY_USED",
        "TICKET_BATCH_ALREADY_EXISTS",
        "TICKET_NOT_FOUND",
        "TICKET_NOT_LINKED",
        "TICKET_REVOKED",
        "TOO_MANY_ATTEMPTS",
        "TOO_MANY_LOGIN_ATTEMPTS",
        "TOO_MANY_LOGIN_CODE_REQUESTS",
        "TOO_MANY_OTP_ATTEMPTS",
        "USERNAME_ALREADY_TAKEN",
        "USERNAME_PROFANITY",
        "USER_ALREADY_EXISTS",
        "USER_ALREADY_HAS_PROVIDER_LINKED",
        "USER_ALREADY_HAS_TICKET_LINKED",
        "USER_HAS_NO_EMAIL",
        "USER_NOT_AUTHENTICATED",
        "USER_NOT_FOUND",
        "VALIDATION_ERROR",
        "VK_MESSAGES_NOT_ALLOWED",
        "VOTE_NOT_FOUND",
        "VOTING_DISABLED",
        "VOTING_TICKET_REQUIRED",
        WeakPassword,
    ];
}
