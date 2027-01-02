// @vitest-environment jsdom

import { describe, expect, it, onTestFinished, vi } from 'vitest';
import { effectScope } from 'vue';

import { useMinuteClock } from './useMinuteClock';

describe('useMinuteClock', () => {
	it('shares one minute interval across active scopes and stops when all dispose', async () => {
		vi.useFakeTimers();
		onTestFinished(() => {
			vi.useRealTimers();
		});

		const first = effectScope();
		const second = effectScope();
		const clockA = first.run(() => useMinuteClock());
		const clockB = second.run(() => useMinuteClock());
		if (!clockA || !clockB) throw new Error('Expected active scopes');

		expect(clockA).toBe(clockB);
		expect(vi.getTimerCount()).toBe(1);

		const initial = clockA.value;
		await vi.advanceTimersByTimeAsync(60_000);
		expect(clockB.value).toBeGreaterThanOrEqual(initial + 60_000);

		first.stop();
		expect(vi.getTimerCount()).toBe(1);

		second.stop();
		expect(vi.getTimerCount()).toBe(0);
	});
});
