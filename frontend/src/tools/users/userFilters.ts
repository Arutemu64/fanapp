import type { UserRole } from '#lib/api/generated/index.js';

import { USER_ROLES } from '#lib/constants/users.js';
import { type QueryInput, readQueryParam } from '#lib/utils/queryParams.js';

export interface UserFilters {
	search: string;
	role: UserRole | null;
	hasTicket: boolean | null;
}

function isUserRole(value: string | null): value is UserRole {
	return USER_ROLES.some((role) => role === value);
}

export function parseUserFilters(query: QueryInput): UserFilters {
	const role = readQueryParam(query, 'role');
	const ticket = readQueryParam(query, 'ticket');
	let hasTicket: boolean | null = null;
	if (ticket === 'yes' || ticket === 'no') {
		hasTicket = ticket === 'yes';
	}
	return {
		search: readQueryParam(query, 'q')?.trim() ?? '',
		role: isUserRole(role) ? role : null,
		hasTicket
	};
}

export function toUserFiltersQuery(filters: UserFilters): Record<string, string> {
	const query: Record<string, string> = {};
	const search = filters.search.trim();
	if (search) {
		query.q = search;
	}
	if (filters.role) {
		query.role = filters.role;
	}
	if (filters.hasTicket !== null) {
		query.ticket = filters.hasTicket ? 'yes' : 'no';
	}
	return query;
}
