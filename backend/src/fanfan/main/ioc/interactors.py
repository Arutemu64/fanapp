from dishka import Provider, Scope, provide, provide_all

from fanfan.adapters.config.models import EnvConfig
from fanfan.application.interactors import (
    cosplay,
    current_user,
    demo,
    feedback,
    permissions,
    push_sub,
    quest,
    schedule,
    schedule_mgmt,
    settings,
    sse,
    subscriptions,
    sync,
    tickets,
    users,
    voting,
)
from fanfan.application.interactors.auth import credentials, login, social
from fanfan.application.interactors.notifications import delivery, feed, mailings
from fanfan.application.interactors.notifications import (
    schedule as notification_schedule,
)
from fanfan.presentation.web.festengine.config import FestEngineConfig


class InteractorsProvider(Provider):
    scope = Scope.REQUEST

    @provide(scope=Scope.APP)
    def get_festengine_config(self, config: EnvConfig) -> FestEngineConfig:
        return config.festengine

    @provide(scope=Scope.APP)
    def get_notification_config(self, config: EnvConfig) -> delivery.NotificationConfig:
        return config.notification

    auth_interactors = provide_all(
        credentials.ChangeEmail,
        credentials.ChangePassword,
        credentials.ConfirmEmailCode,
        credentials.SendEmailConfirmationCode,
        login.AuthenticateUser,
        login.GetCaptchaChallenge,
        login.LoginWithCode,
        login.LogoutUser,
        login.PurgeExpiredState,
        login.RequestLoginCode,
        login.SendLoginCodeEmail,
        social.AuthorizeSocialLogin,
    )
    cosplay_interactors = provide_all(cosplay.SyncCosplay)
    current_user_interactors = provide_all(
        current_user.EnableTelegramNotifications,
        current_user.EnableVkNotifications,
        current_user.GetCurrentUser,
        current_user.LinkSocialAccount,
        current_user.SuggestUsername,
        current_user.UnlinkSocialAccount,
        current_user.UpdateCurrentUser,
        current_user.UpdateUserSettings,
    )
    demo_interactors = provide_all(demo.SeedDemoData)
    feedback_interactors = provide_all(
        feedback.ListFeedback,
        feedback.SubmitFeedback,
    )
    notifications_interactors = provide_all(
        delivery.CreateNotification,
        delivery.SendNotification,
        delivery.SendPersonalNotification,
        delivery.SendTestNotification,
        feed.GetUnreadNotificationsCount,
        feed.ListUserNotifications,
        feed.MarkAllRead,
        feed.MarkNotificationsRead,
        feed.PurgeNotifications,
        mailings.CancelMailing,
        mailings.DeleteMailingNotifications,
        mailings.ListBroadcasts,
        mailings.ProcessBroadcast,
        mailings.SendBroadcast,
        notification_schedule.SendScheduleChangeNotifications,
    )
    permissions_interactors = provide_all(
        permissions.GrantPermission,
        permissions.ListUserPermissions,
        permissions.RevokePermission,
    )
    push_sub_interactors = provide_all(
        push_sub.CheckPushSubscription,
        push_sub.CreatePushSubscription,
        push_sub.DeletePushSubscription,
    )
    quest_interactors = provide_all(
        quest.AwardQuestPoints,
        quest.CancelQuestAward,
        quest.FindQuestPlayers,
        quest.GetQuest,
        quest.GetQuestPlayer,
        quest.ListQuestAwards,
        quest.ListQuestHistory,
    )
    schedule_interactors = provide_all(
        schedule.GetSchedule,
        schedule.GetScheduleSettings,
        schedule.ImportSchedule,
        schedule.PublishScheduleUpdated,
        schedule.UpdateScheduleSettings,
    )
    schedule_mgmt_interactors = provide_all(
        schedule_mgmt.ApplyStageConsoleAction,
        schedule_mgmt.ListScheduleChanges,
        schedule_mgmt.MoveScheduleEvent,
        schedule_mgmt.SetCurrentScheduleEvent,
        schedule_mgmt.UndoScheduleChange,
        schedule_mgmt.UpdateScheduleEventSkip,
    )
    settings_interactors = provide_all(
        settings.GetPublicConfig,
        settings.GetSettings,
        settings.UpdateSettings,
    )
    sse_interactors = provide_all(sse.StreamEvents)
    subscriptions_interactors = provide_all(
        subscriptions.CreateSubscription,
        subscriptions.DeleteSubscription,
        subscriptions.ListSubscriptions,
    )
    sync_interactors = provide_all(
        sync.ExecuteCosplaySync,
        sync.ExecuteTicketsSync,
        sync.GetSyncSources,
        sync.RequestSync,
    )
    tickets_interactors = provide_all(
        tickets.GenerateTickets,
        tickets.GetTCloudEventRoles,
        tickets.LinkTicket,
        tickets.ListTickets,
        tickets.ProcessTicketOrder,
        tickets.SetTCloudEventRoles,
        tickets.SyncTickets,
    )
    users_interactors = provide_all(
        users.CreateUser,
        users.GetUser,
        users.ListUsers,
        users.SetUserPermission,
        users.SetUserRole,
        users.UnlinkUserTicket,
    )
    voting_interactors = provide_all(
        voting.AddVote,
        voting.CancelVote,
        voting.DrawVotingContestWinner,
        voting.GetVotingDashboard,
        voting.GetVotingNomination,
        voting.GetVotingStatus,
        voting.ListVotingNominations,
        voting.SetNominationVotable,
        voting.SetVotingTimeRange,
    )
