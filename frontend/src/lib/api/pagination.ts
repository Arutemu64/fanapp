type Cursor = string | Record<string, never>;

export function pagination<T extends { nextCursor: string | null }>(): {
	initialPageParam: Cursor;
	getNextPageParam: (last: T, allPages: T[]) => Cursor | undefined;
} {
	return {
		initialPageParam: {},
		getNextPageParam: (last) => last.nextCursor ?? undefined
	};
}
