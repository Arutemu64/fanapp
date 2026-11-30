import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { createDebounce } from './debounce.js';

describe('createDebounce', () => {
	beforeEach(() => vi.useFakeTimers());
	afterEach(() => vi.useRealTimers());

	it('runs only the latest callback and clears pending before invoking it', () => {
		const debounce = createDebounce(300);
		const first = vi.fn();
		const latest = vi.fn(() => expect(debounce.pending).toBe(false));

		debounce.schedule(first);
		vi.advanceTimersByTime(200);
		debounce.schedule(latest);
		vi.advanceTimersByTime(299);
		expect(debounce.pending).toBe(true);
		expect(first).not.toHaveBeenCalled();
		expect(latest).not.toHaveBeenCalled();

		vi.advanceTimersByTime(1);
		expect(latest).toHaveBeenCalledTimes(1);
	});

	it('cancels pending work without affecting another instance', () => {
		const debounce = createDebounce(300);
		const canceled = vi.fn();
		const other = vi.fn();

		debounce.schedule(canceled);
		createDebounce(300).schedule(other);
		debounce.cancel();
		expect(debounce.pending).toBe(false);

		vi.advanceTimersByTime(300);
		expect(canceled).not.toHaveBeenCalled();
		expect(other).toHaveBeenCalledTimes(1);
	});
});
