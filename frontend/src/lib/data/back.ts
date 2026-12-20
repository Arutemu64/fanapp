import type { BackTarget } from '#lib/types/navigation.js';

import { m } from '#lib/paraglide/messages.js';
import { navItemCurrent, tabHref } from '#lib/utils/nav.js';
import { resolvePath } from '#lib/utils/paths.js';

import { PRIMARY_NAV_ITEMS } from './nav';

const parents = [
	{ href: 'tools/users', label: m.users_back },
	{ href: 'tools', label: m.tools_back }
] as const;

export function parentTarget(pathname: string): BackTarget | undefined {
	if (pathname === resolvePath('notifications')) return { href: '', label: m.common_to_home() };
	for (const parent of parents) {
		if (navItemCurrent(pathname, parent) === 'location') {
			return { href: parent.href, label: parent.label() };
		}
	}
	const tab = PRIMARY_NAV_ITEMS.find((item) => navItemCurrent(pathname, item) === 'location');
	if (tab) return { href: tab.href, label: tab.backLabel() };
	return undefined;
}

export function headerBack(
	pathname: string,
	searches: Readonly<Record<string, string>>,
	origin?: URL
) {
	if (pathname === resolvePath('notifications') && origin) {
		return { href: origin.href, pathname: origin.pathname, label: m.common_back() };
	}
	const target = parentTarget(pathname);
	if (!target) return undefined;
	return {
		href: tabHref(target.href, searches),
		pathname: resolvePath(target.href),
		label: target.label
	};
}
