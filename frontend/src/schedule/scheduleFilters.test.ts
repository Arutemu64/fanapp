import { describe, expect, it } from 'vitest';

import { parseScheduleFilters, toScheduleFiltersQuery } from './scheduleFilters';

describe('parseScheduleFilters', () => {
	it('reads every filter from URLSearchParams and route query objects', () => {
		const params = new URLSearchParams('q=%20косплей%20&scope=mine');
		expect(parseScheduleFilters(params)).toEqual({ search: 'косплей', onlySubscribed: true });
		expect(parseScheduleFilters({ q: ' косплей ', scope: 'mine' })).toEqual({
			search: 'косплей',
			onlySubscribed: true
		});
	});

	it('treats missing or unknown values as no filter', () => {
		const params = new URLSearchParams('scope=everything');
		expect(parseScheduleFilters(params)).toEqual({ search: '', onlySubscribed: false });
	});
});

describe('toScheduleFiltersQuery', () => {
	it('round-trips through parseScheduleFilters', () => {
		const filters = { search: 'Дефиле 12', onlySubscribed: true };
		const query = toScheduleFiltersQuery(filters);
		expect(parseScheduleFilters(query)).toEqual(filters);
	});

	it('returns an empty object when nothing is filtered', () => {
		expect(toScheduleFiltersQuery({ search: '  ', onlySubscribed: false })).toEqual({});
	});
});
