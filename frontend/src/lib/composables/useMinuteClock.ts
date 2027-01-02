import { useIntervalFn, useTimestamp } from '@vueuse/core';

export function useMinuteClock() {
	return useTimestamp({ scheduler: (cb) => useIntervalFn(cb, 60_000) });
}
