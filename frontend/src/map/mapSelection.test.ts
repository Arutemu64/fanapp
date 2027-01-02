import { describe, expect, it } from 'vitest';

import { parseMapSelection, toMapSelectionQuery } from './mapSelection';

describe('parseMapSelection', () => {
	it('finds the floor from the place ID', () => {
		const params = new URLSearchParams('place=red-corner');
		expect(parseMapSelection(params)).toEqual({ floorId: 'floor-2-3', placeId: 'red-corner' });
		expect(parseMapSelection({ place: 'red-corner' })).toEqual({
			floorId: 'floor-2-3',
			placeId: 'red-corner'
		});
	});

	it('follows a place to its current plan even with an outdated floor', () => {
		const params = new URLSearchParams('floor=floor-1&place=photo-zone');
		expect(parseMapSelection(params)).toEqual({ floorId: 'floor-2-3', placeId: 'photo-zone' });
	});

	it('ignores display numbers in links', () => {
		expect(parseMapSelection(new URLSearchParams('place=7')).placeId).toBeNull();
	});

	it('opens the first floor with nothing picked for a bare /map', () => {
		expect(parseMapSelection(new URLSearchParams())).toEqual({
			floorId: 'floor-1',
			placeId: null
		});
	});

	it('drops an unknown floor and a place that is not on the floor', () => {
		const params = new URLSearchParams('floor=roof&place=missing');
		expect(parseMapSelection(params)).toEqual({ floorId: 'floor-1', placeId: null });
	});
});

describe('toMapSelectionQuery', () => {
	it('round-trips through parseMapSelection', () => {
		const selection = { floorId: 'floor-2-3', placeId: 'photo-zone' };
		const query = toMapSelectionQuery(selection);
		expect(query).toEqual({ place: 'photo-zone' });
		expect(parseMapSelection(query)).toEqual(selection);
	});

	it('leaves the first floor with nothing picked as an empty query', () => {
		expect(toMapSelectionQuery({ floorId: 'floor-1', placeId: null })).toEqual({});
	});
});
