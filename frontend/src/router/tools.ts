import type { RouteRecordRaw } from 'vue-router';

import type { ToolKey } from '#lib/data/tools.js';

import { m } from '#lib/paraglide/messages.js';

declare module 'vue-router' {
	interface RouteMeta {
		headerTitle?: 'dynamic' | (() => string);
		titlePlacement?: 'content';
		tabScrollTop?: number;
		tab?: '/' | '/schedule' | '/map' | '/voting' | '/profile';
		protected?: boolean;
		tool?: ToolKey;
	}
}

export const toolsRoute: RouteRecordRaw = {
	path: '/tools',
	meta: { protected: true, tab: '/profile' },
	component: () => import('../tools/ToolsLayout.vue'),
	children: [
		{
			path: '',
			name: 'tools',
			meta: { headerTitle: m.tools_title },
			component: () => import('../tools/ToolsHub.vue')
		},
		{
			path: 'quest',
			meta: { tool: 'quest' },
			component: () => import('../tools/quest/QuestTool.vue')
		},
		{
			path: 'users',
			meta: { tool: 'users' },
			component: () => import('../tools/users/UsersTool.vue')
		},
		{
			path: 'users/:id',
			name: 'staff-user',
			meta: { headerTitle: m.user_title, tool: 'users' },
			props: true,
			component: () => import('../tools/users/UserDetails.vue')
		},
		{
			path: 'tickets',
			meta: { tool: 'tickets' },
			component: () => import('../tools/tickets/TicketsTool.vue')
		},
		{
			path: 'sync',
			meta: { tool: 'sync' },
			component: () => import('../tools/sync/SyncSources.vue')
		},
		{
			path: 'schedule',
			meta: { tool: 'schedule' },
			component: () => import('../tools/schedule/ScheduleTool.vue')
		},
		{
			path: 'settings',
			meta: { tool: 'settings' },
			component: () => import('../tools/settings/SettingsTool.vue')
		},
		{
			path: 'voting',
			meta: { tool: 'voting' },
			component: () => import('../tools/voting/VotingTool.vue')
		},
		{
			path: 'feedback',
			meta: { tool: 'feedback' },
			component: () => import('../tools/FeedbackTool.vue')
		},
		{
			path: 'broadcast',
			meta: { tool: 'broadcast' },
			component: () => import('../tools/broadcast/BroadcastTool.vue')
		}
	]
};
