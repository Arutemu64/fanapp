import {
	createRouter,
	createWebHistory,
	type RouteLocationNormalized,
	type RouteRecordRaw,
	type RouterHistory
} from 'vue-router';

import { toolFor, type ToolKey } from '#lib/data/tools.js';
import { m } from '#lib/paraglide/messages.js';
import { canReloadForChunk, isChunkLoadError } from '#lib/runtime.js';
import { loginTarget, type useSessionStore } from '#lib/stores/session.js';

import { toolsRoute } from './tools.js';

type SessionStore = ReturnType<typeof useSessionStore>;

const routes: RouteRecordRaw[] = [
	toolsRoute,
	{
		path: '/voting',
		name: 'voting',
		meta: { headerTitle: m.nav_voting, tab: '/voting' },
		component: () => import('../pages/VotingPage.vue')
	},
	{
		path: '/voting/:nominationCode',
		name: 'nomination',
		props: true,
		meta: { headerTitle: 'dynamic', tab: '/voting' },
		component: () => import('../pages/NominationPage.vue')
	},
	{
		path: '/profile/notifications',
		name: 'notification-settings',
		meta: { headerTitle: m.notifications_settings_title, protected: true, tab: '/profile' },
		component: () => import('../pages/NotificationSettingsPage.vue')
	},
	{
		path: '/notifications',
		name: 'notifications',
		meta: { headerTitle: m.notifications_title, protected: true },
		component: () => import('../pages/NotificationsPage.vue')
	},
	{
		path: '/feedback',
		name: 'feedback',
		meta: { headerTitle: m.feedback_title, protected: true, tab: '/profile' },
		component: () => import('../pages/FeedbackPage.vue')
	},
	{
		path: '/profile/quest',
		name: 'quest',
		meta: { headerTitle: m.quest_title, protected: true, tab: '/profile' },
		component: () => import('../pages/QuestPage.vue')
	},
	{
		path: '/profile/ticket',
		name: 'ticket',
		meta: { headerTitle: m.ticket_title, protected: true, tab: '/profile' },
		component: () => import('../pages/TicketPage.vue')
	},
	{
		path: '/login',
		name: 'login',
		meta: { titlePlacement: 'content' },
		component: () => import('../pages/LoginPage.vue')
	},
	{
		path: '/map',
		name: 'map',
		meta: { headerTitle: m.nav_map, tab: '/map' },
		component: () => import('../pages/MapPage.vue')
	},
	{
		path: '/schedule',
		name: 'schedule',
		meta: { headerTitle: m.nav_schedule, tab: '/schedule' },
		component: () => import('../pages/SchedulePage.vue')
	},
	{
		path: '/schedule/changes',
		name: 'schedule-changes',
		meta: { headerTitle: m.schedule_changes_title, protected: true, tab: '/schedule' },
		component: () => import('../pages/ScheduleChangesPage.vue')
	},
	{
		path: '/profile',
		name: 'profile',
		meta: { headerTitle: m.nav_profile, tab: '/profile' },
		component: () => import('../pages/ProfilePage.vue')
	},
	{
		path: '/profile/account',
		name: 'account',
		meta: { headerTitle: m.account_title, protected: true, tab: '/profile' },
		component: () => import('../pages/AccountPage.vue')
	},
	{
		path: '/',
		name: 'home',
		meta: { headerTitle: m.app_name, tab: '/' },
		component: () => import('../pages/HomePage.vue')
	},
	{
		path: '/guide/:slug',
		name: 'guide',
		props: true,
		meta: { headerTitle: 'dynamic', tab: '/' },
		component: () => import('../pages/GuidePage.vue')
	},
	{
		path: '/:pathMatch(.*)*',
		meta: { titlePlacement: 'content' },
		component: () => import('../pages/MissingPage.vue')
	}
];

function onlineTool(key: ToolKey | undefined) {
	return key && !toolFor(key)?.worksOffline;
}

function needsSessionCheck(to: RouteLocationNormalized) {
	return Boolean(to.meta.protected) || to.name === 'login' || to.name === 'profile';
}

export function createAppRouter(
	readySession: Promise<SessionStore>,
	history: RouterHistory = createWebHistory()
) {
	const router = createRouter({
		history,
		routes,
		// eslint-disable-next-line @typescript-eslint/no-deprecated -- ScrollRestoration replacement is still in vue-router/experimental
		scrollBehavior: (to, from, saved) => {
			if (saved) return saved;
			if (to.path === from.path) return false;
			return { top: to.meta.tabScrollTop ?? 0 };
		}
	});
	router.beforeEach(async (to) => {
		if (!needsSessionCheck(to)) return;
		const session = await readySession;
		if (to.meta.protected && session.user === null)
			return { name: 'login', query: { next: to.fullPath } };
		if (!session.reachable && onlineTool(to.meta.tool)) return '/tools';
		if (to.name === 'login' && session.user) return loginTarget(to.query.next);
	});
	router.onError((error: unknown, to) => {
		if (!isChunkLoadError(error)) {
			console.error(error);
			return;
		}
		if (canReloadForChunk()) location.assign(to.fullPath);
	});
	return router;
}
