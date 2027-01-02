import {
	createRouter,
	createWebHistory,
	type RouteLocationNormalized,
	type RouteRecordRaw,
	type RouterHistory
} from 'vue-router';

import { toolFor, type ToolKey } from '#lib/data/tools.js';
import { canReloadForChunk, isChunkLoadError } from '#lib/runtime.js';
import { loginTarget, type useSessionStore } from '#lib/stores/session.js';

import { toolsRoute } from './tools.js';

type SessionStore = ReturnType<typeof useSessionStore>;

const routes: RouteRecordRaw[] = [
	toolsRoute,
	{
		path: '/voting',
		name: 'voting',
		meta: { tab: '/voting' },
		component: () => import('../pages/VotingPage.vue')
	},
	{
		path: '/voting/:nominationCode',
		name: 'nomination',
		props: true,
		meta: { tab: '/voting' },
		component: () => import('../pages/NominationPage.vue')
	},
	{
		path: '/profile/notifications',
		name: 'notification-settings',
		meta: { protected: true, tab: '/profile' },
		component: () => import('../pages/NotificationSettingsPage.vue')
	},
	{
		path: '/notifications',
		name: 'notifications',
		meta: { protected: true },
		component: () => import('../pages/NotificationsPage.vue')
	},
	{
		path: '/feedback',
		name: 'feedback',
		meta: { protected: true, tab: '/profile' },
		component: () => import('../pages/FeedbackPage.vue')
	},
	{
		path: '/profile/quest',
		name: 'quest',
		meta: { protected: true, tab: '/profile' },
		component: () => import('../pages/QuestPage.vue')
	},
	{
		path: '/profile/ticket',
		name: 'ticket',
		meta: { protected: true, tab: '/profile' },
		component: () => import('../pages/TicketPage.vue')
	},
	{ path: '/login', name: 'login', component: () => import('../pages/LoginPage.vue') },
	{
		path: '/map',
		name: 'map',
		meta: { tab: '/map' },
		component: () => import('../pages/MapPage.vue')
	},
	{
		path: '/schedule',
		name: 'schedule',
		meta: { tab: '/schedule' },
		component: () => import('../pages/SchedulePage.vue')
	},
	{
		path: '/schedule/changes',
		name: 'schedule-changes',
		meta: { protected: true, tab: '/schedule' },
		component: () => import('../pages/ScheduleChangesPage.vue')
	},
	{
		path: '/profile',
		name: 'profile',
		meta: { tab: '/profile' },
		component: () => import('../pages/ProfilePage.vue')
	},
	{
		path: '/profile/account',
		name: 'account',
		meta: { protected: true, tab: '/profile' },
		component: () => import('../pages/AccountPage.vue')
	},
	{ path: '/', name: 'home', meta: { tab: '/' }, component: () => import('../pages/HomePage.vue') },
	{
		path: '/guide/:slug',
		name: 'guide',
		props: true,
		meta: { tab: '/' },
		component: () => import('../pages/GuidePage.vue')
	},
	{ path: '/:pathMatch(.*)*', component: () => import('../pages/MissingPage.vue') }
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
