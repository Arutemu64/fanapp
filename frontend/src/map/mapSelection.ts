import { maps } from '#lib/data/maps.js';
import { type QueryInput, readQueryParam } from '#lib/utils/queryParams.js';

export interface MapSelection {
	floorId: string;
	placeId: string | null;
}

export function parseMapSelection(query: QueryInput): MapSelection {
	const floor = readQueryParam(query, 'floor');
	const id = readQueryParam(query, 'place');
	const target = maps.find((entry) => entry.points.some((point) => point.id === id));
	if (target) return { floorId: target.id, placeId: id };
	const fallback = maps.find((entry) => entry.id === floor) ?? maps[0];
	return { floorId: fallback?.id ?? '', placeId: null };
}

export function toMapSelectionQuery(selection: MapSelection): Record<string, string> {
	if (selection.placeId) return { place: selection.placeId };
	if (selection.floorId === maps[0]?.id) return {};
	return { floor: selection.floorId };
}
