import { describe, expect, it } from 'vitest';

import { parseUserFilters, toUserFiltersQuery } from './userFilters';

describe('parseUserFilters', () => {
	it('reads every filter from URLSearchParams and route query objects', () => {
		const params = new URLSearchParams('q=%20anna%20&role=volunteer&ticket=no');
		expect(parseUserFilters(params)).toEqual({
			search: 'anna',
			role: 'volunteer',
			hasTicket: false
		});
		expect(parseUserFilters({ q: ' anna ', role: 'volunteer', ticket: 'no' })).toEqual({
			search: 'anna',
			role: 'volunteer',
			hasTicket: false
		});
	});

	it('treats missing or unknown values as no filter', () => {
		const params = new URLSearchParams('role=admin&ticket=maybe');
		expect(parseUserFilters(params)).toEqual({ search: '', role: null, hasTicket: null });
	});
});

describe('toUserFiltersQuery', () => {
	it('round-trips through parseUserFilters', () => {
		const filters = { search: 'FAN-12', role: 'organizer' as const, hasTicket: true };
		const query = toUserFiltersQuery(filters);
		expect(parseUserFilters(query)).toEqual(filters);
	});

	it('returns an empty object when nothing is filtered', () => {
		expect(toUserFiltersQuery({ search: '  ', role: null, hasTicket: null })).toEqual({});
	});
});
