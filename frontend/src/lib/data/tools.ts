import type { Component } from 'vue';

import {
	Award,
	CalendarCog,
	Coins,
	Megaphone,
	MessageSquare,
	RotateCw,
	SlidersHorizontal,
	Ticket,
	Users
} from '@lucide/vue';

import type {
	CurrentUserResponse,
	Permission,
	PublicConfigResponse
} from '#lib/api/generated/index.js';

import { m } from '#lib/paraglide/messages.js';
import { hasPermission, isStaff } from '#lib/utils/permissions.js';

export type ToolKey =
	| 'broadcast'
	| 'feedback'
	| 'quest'
	| 'schedule'
	| 'settings'
	| 'sync'
	| 'tickets'
	| 'users'
	| 'voting';

interface Tool {
	key: ToolKey;
	title: () => string;
	description: () => string;
	icon: Component;
	anyOf: Permission[];
	requiresQuest?: boolean;
	worksOffline?: boolean;
	forbidden: () => string;
}

export type ToolConfig = Pick<PublicConfigResponse, 'questEnabled'>;

const TOOLS: Tool[] = [
	{
		key: 'settings',
		title: m.tool_settings,
		description: m.tool_settings_description,
		icon: SlidersHorizontal,
		anyOf: ['settings:manage'],
		forbidden: m.settings_forbidden
	},
	{
		key: 'voting',
		title: m.nav_voting,
		description: m.tool_voting_description,
		icon: Award,
		anyOf: ['voting:manage'],
		forbidden: m.voting_admin_forbidden
	},
	{
		key: 'schedule',
		title: m.nav_schedule,
		description: m.tool_schedule_description,
		icon: CalendarCog,
		anyOf: ['schedule:setup'],
		forbidden: m.schedule_tool_forbidden
	},
	{
		key: 'broadcast',
		title: m.tool_broadcast,
		description: m.tool_broadcast_description,
		icon: Megaphone,
		anyOf: ['notifications:send'],
		forbidden: m.broadcast_forbidden
	},
	{
		key: 'tickets',
		title: m.tool_tickets,
		description: m.tool_tickets_description,
		icon: Ticket,
		anyOf: ['tickets:manage', 'sync:run'],
		forbidden: m.tickets_forbidden
	},
	{
		key: 'sync',
		title: m.tool_sync,
		description: m.tool_sync_description,
		icon: RotateCw,
		anyOf: ['sync:run'],
		forbidden: m.sync_forbidden
	},
	{
		key: 'feedback',
		title: m.tool_feedback,
		description: m.tool_feedback_description,
		icon: MessageSquare,
		anyOf: ['feedback:read'],
		forbidden: m.tool_feedback_forbidden
	},
	{
		key: 'users',
		title: m.tool_users,
		description: m.tool_users_description,
		icon: Users,
		anyOf: ['users:read'],
		forbidden: m.users_forbidden
	},
	{
		key: 'quest',
		title: m.tool_quest,
		description: m.tool_quest_description,
		icon: Coins,
		anyOf: ['quest:award', 'quest:manage'],
		requiresQuest: true,
		worksOffline: true,
		forbidden: m.tool_quest_forbidden
	}
];

export function toolsFor(user: CurrentUserResponse | null | undefined, config?: ToolConfig) {
	if (!isStaff(user)) return [];
	return TOOLS.filter(
		(tool) =>
			(!tool.requiresQuest || config?.questEnabled) &&
			tool.anyOf.some((permission) => hasPermission(user, permission))
	);
}

export function toolFor(key: ToolKey | undefined) {
	return TOOLS.find((tool) => tool.key === key);
}
