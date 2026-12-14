import type { Layout } from './maps/layout';

import { layout } from './maps/layout';

export const WALL_WIDTH = 9;

export function resolveMaps(layouts: Layout[]) {
	return layouts.map(({ plan, places }) => {
		const points = places.map(({ spaces, ...place }) => {
			const areas = spaces.map((space) => {
				if (typeof space !== 'string') return space;
				const area = plan.spaces[space];
				if (!area) throw new Error(`${plan.id}/${place.id}: unknown space "${space}"`);
				return area;
			});
			return { ...place, floor: areas[0]?.floor, areas };
		});
		const zones = points.flatMap(({ id, number, areas }) =>
			areas.map((area) => ({ ...area, id, number }))
		);
		return { id: plan.id, label: plan.label, alt: plan.alt, plan: { ...plan, zones }, points };
	});
}

export const maps = resolveMaps(layout);
