import type { LocationQuery } from 'vue-router';

export type QueryInput = LocationQuery | Pick<URLSearchParams, 'get'>;

export function readQueryParam(source: QueryInput, name: string): string | null {
	if ('get' in source && typeof source.get === 'function') {
		return source.get(name);
	}
	const val = (source as LocationQuery)[name];
	if (Array.isArray(val)) return typeof val[0] === 'string' ? val[0] : null;
	return typeof val === 'string' ? val : null;
}
