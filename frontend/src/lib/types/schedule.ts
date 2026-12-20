import type { ScheduleEntryResponse } from '#lib/api/generated/index.js';
export type ScheduleBlockStartResponse = Extract<ScheduleEntryResponse, { type: 'block_start' }>;
export type ScheduleEventFullResponse = Extract<ScheduleEntryResponse, { type: 'event' }>;

export type EventSubscription =
	| { id: string; leadMinutes: number; queued: false }
	| { id: null; leadMinutes: number; queued: true };

export type ScheduleEventWithSubscription = ScheduleEventFullResponse & {
	// Derived from the schedule's `currentEventId`.
	is_current: boolean;
	user_subscription: EventSubscription | null;
};

export type ScheduleEntryWithSubscription =
	ScheduleEventWithSubscription | ScheduleBlockStartResponse;
