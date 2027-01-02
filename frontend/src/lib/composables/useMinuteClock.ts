import { createSharedComposable, useIntervalFn, useTimestamp } from '@vueuse/core';

export const useMinuteClock = createSharedComposable(() =>
	useTimestamp({ scheduler: (cb) => useIntervalFn(cb, 60_000) })
);
