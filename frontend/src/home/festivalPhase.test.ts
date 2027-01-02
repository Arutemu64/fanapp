import { describe, expect, it } from 'vitest';

import { getFestivalPhase } from './festivalPhase';

describe('getFestivalPhase', () => {
	const start = 1_000;
	const end = 2_000;

	it('flips at each boundary instant', () => {
		expect(getFestivalPhase(999, start, end)).toBe('before');
		expect(getFestivalPhase(1_000, start, end)).toBe('during');
		expect(getFestivalPhase(1_999, start, end)).toBe('during');
		expect(getFestivalPhase(2_000, start, end)).toBe('after');
	});
});
