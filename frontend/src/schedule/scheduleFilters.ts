import { type QueryInput, readQueryParam } from '#lib/utils/queryParams.js';

export interface ScheduleFilters {
	search: string;
	onlySubscribed: boolean;
}

export function parseScheduleFilters(query: QueryInput): ScheduleFilters {
	return {
		search: readQueryParam(query, 'q')?.trim() ?? '',
		onlySubscribed: readQueryParam(query, 'scope') === 'mine'
	};
}

export function toScheduleFiltersQuery(filters: ScheduleFilters): Record<string, string> {
	const query: Record<string, string> = {};
	const search = filters.search.trim();
	if (search) {
		query.q = search;
	}
	if (filters.onlySubscribed) {
		query.scope = 'mine';
	}
	return query;
}
