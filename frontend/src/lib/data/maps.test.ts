import { describe, expect, it } from 'vitest';

import { maps, resolveMaps } from './maps';
import { layout } from './maps/layout';
import { ground } from './maps/venue';

function expectUnique(values: (string | number)[]) {
	expect(values).toEqual([...new Set(values)]);
}

it('keeps plan IDs unique and place links unambiguous across plans', () => {
	expect(maps.length).toBeGreaterThan(0);
	expectUnique(maps.map((map) => map.id));
	const ids = maps.flatMap((map) => map.points.map((point) => point.id));
	expectUnique(ids);
	for (const id of ids) expect(id).toMatch(/^[a-z][a-z0-9-]*$/);
});

describe.each(maps)('$id', ({ points, plan }) => {
	it('assigns each location once and keeps display numbers unique', () => {
		expect(points.length).toBeGreaterThan(0);
		expectUnique(points.map((point) => point.number));
		expectUnique(plan.zones.map(({ x, y, w, h }) => [x, y, w, h].join(',')));
	});
	it.each(points)('$id has a positive number and at least one space on the same floor', (point) => {
		expect(Number.isInteger(point.number)).toBe(true);
		expect(point.number).toBeGreaterThan(0);
		expect(point.areas.length).toBeGreaterThan(0);
		for (const area of point.areas) expect(area.floor).toBe(point.floor);
	});
	const spaces = [
		...Object.entries(plan.spaces),
		...plan.zones.map((zone) => [zone.id, zone] as [string, typeof zone])
	];
	it.each(spaces)('%s (area %#) fits inside the drawing', (_key, area) => {
		const box = plan.viewBox.split(/\s+/).map(Number);
		expect(box).toHaveLength(4);
		const [left = 0, top = 0, width = 0, height = 0] = box;
		expect(area.w).toBeGreaterThan(0);
		expect(area.h).toBeGreaterThan(0);
		expect(area.x).toBeGreaterThanOrEqual(left);
		expect(area.y).toBeGreaterThanOrEqual(top);
		expect(area.x + area.w).toBeLessThanOrEqual(left + width);
		expect(area.y + area.h).toBeLessThanOrEqual(top + height);
	});
});

it('preserves assignments when the legend is reordered', () => {
	const reversed = layout.map(({ plan, places }) => ({ plan, places: [...places].reverse() }));
	const zones = resolveMaps(reversed).flatMap((map) => map.plan.zones);
	expect(zones).toEqual(expect.arrayContaining(maps.flatMap((map) => map.plan.zones)));
});

it('resolves new numbers and temporary booths without changing the venue', () => {
	const booth = { x: 300, y: 400, w: 30, h: 30 };
	const place = { id: 'guest', number: 31, name: () => 'Guest', spaces: ['east-booth', booth] };
	const [map] = resolveMaps([{ plan: ground, places: [place] }]);
	expect(map?.plan.zones).toEqual([
		{ ...ground.spaces['east-booth'], id: 'guest', number: 31 },
		{ ...booth, id: 'guest', number: 31 }
	]);
});

it('identifies the offending plan, place and missing space', () => {
	const place = { id: 'guest', number: 31, name: () => 'Guest', spaces: ['missing'] };
	expect(() => resolveMaps([{ plan: ground, places: [place] }])).toThrow(
		'floor-1/guest: unknown space "missing"'
	);
});
