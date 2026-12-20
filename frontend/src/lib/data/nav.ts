import type { Path } from '$app/types';
import type { Component } from 'svelte';

import Calendar from '@lucide/svelte/icons/calendar';
import CircleUser from '@lucide/svelte/icons/circle-user';
import House from '@lucide/svelte/icons/house';
import MapIcon from '@lucide/svelte/icons/map';
import Vote from '@lucide/svelte/icons/vote';

import { m } from '#lib/paraglide/messages.js';
import { resolvePath } from '#lib/utils/paths.js';

export interface PrimaryNavItem {
	label: () => string;
	backLabel: () => string;
	href: Path;
	outlineIcon: Component;
	solidIcon: Component;
	nestedRoots?: Path[];
}

export const PRIMARY_NAV_ITEMS: PrimaryNavItem[] = [
	{
		label: m.nav_home,
		backLabel: m.common_to_home,
		href: '',
		outlineIcon: House,
		solidIcon: House,
		nestedRoots: ['guide' as Path]
	},
	{
		label: m.nav_schedule,
		backLabel: m.schedule_back,
		href: 'schedule',
		outlineIcon: Calendar,
		solidIcon: Calendar
	},
	{
		label: m.nav_map,
		backLabel: m.common_back,
		href: 'map',
		outlineIcon: MapIcon,
		solidIcon: MapIcon
	},
	{
		label: m.nav_voting,
		backLabel: m.voting_back_to_nominations,
		href: 'voting',
		outlineIcon: Vote,
		solidIcon: Vote
	},
	{
		label: m.nav_profile,
		backLabel: m.profile_back,
		href: 'profile',
		outlineIcon: CircleUser,
		solidIcon: CircleUser,
		nestedRoots: ['feedback', 'tools']
	}
];

export const TAB_ROOTS: ReadonlySet<string> = new Set(
	PRIMARY_NAV_ITEMS.map((item) => resolvePath(item.href))
);
