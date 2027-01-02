export type FestivalPhase = 'before' | 'during' | 'after';

export function getFestivalPhase(now: number, startMs: number, endMs: number): FestivalPhase {
	if (now >= endMs) return 'after';
	if (now >= startMs) return 'during';
	return 'before';
}
