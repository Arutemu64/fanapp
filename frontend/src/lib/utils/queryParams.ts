export function queryGetter(query: Record<string, unknown>) {
	return {
		get(name: string): string | null {
			const val = query[name];
			if (Array.isArray(val)) return typeof val[0] === 'string' ? val[0] : null;
			return typeof val === 'string' ? val : null;
		}
	};
}
