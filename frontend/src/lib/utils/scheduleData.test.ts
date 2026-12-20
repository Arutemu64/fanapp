import { describe, expect, it } from 'vitest';

import type { ScheduleResponse, SubscriptionFullResponse } from '#lib/api/generated/index.js';
import type { ScheduleEventWithSubscription } from '#lib/types/schedule.js';

import { mergeSubscriptions, secondsUntilActs } from './scheduleData';

const schedule: ScheduleResponse = {
	currentEventId: null,
	entries: [
		{
			type: 'event',
			id: 'a',
			number: null,
			title: 'A',
			durationSeconds: 300,
			isSkipped: false,
			nominationTitle: null,
			position: null
		},
		{
			type: 'event',
			id: 'b',
			number: null,
			title: 'B',
			durationSeconds: 300,
			isSkipped: false,
			nominationTitle: null,
			position: null
		}
	]
};

const subscriptionToA = {
	id: 'sub-a',
	leadMinutes: 10,
	event: { id: 'a' }
} as SubscriptionFullResponse;

function subscriptionOf(entries: ReturnType<typeof mergeSubscriptions>, id: string) {
	const entry = entries.find((candidate) => candidate.id === id);
	return entry?.type === 'event' ? entry.user_subscription : undefined;
}

describe('mergeSubscriptions', () => {
	it('marks the event the schedule names as current', () => {
		const merged = mergeSubscriptions({ ...schedule, currentEventId: 'b' }, []);

		const current = merged.filter((entry) => entry.type === 'event' && entry.is_current);
		expect(current.map((entry) => entry.id)).toEqual(['b']);
	});

	it("attaches the server's subscriptions by event", () => {
		const merged = mergeSubscriptions(schedule, [subscriptionToA]);

		expect(subscriptionOf(merged, 'a')).toEqual({ id: 'sub-a', leadMinutes: 10, queued: false });
		expect(subscriptionOf(merged, 'b')).toBeNull();
	});

	it('shows a subscribe still in the queue, without an ID', () => {
		const merged = mergeSubscriptions(schedule, [], {
			subscribing: [{ eventId: 'b', leadMinutes: 25 }],
			unsubscribing: []
		});

		expect(subscriptionOf(merged, 'b')).toEqual({ id: null, leadMinutes: 25, queued: true });
	});

	it('hides a subscription whose unsubscribe is still in the queue', () => {
		const merged = mergeSubscriptions(schedule, [subscriptionToA], {
			subscribing: [],
			unsubscribing: ['sub-a']
		});

		expect(subscriptionOf(merged, 'a')).toBeNull();
	});

	it("prefers the server's copy once a queued subscribe has landed", () => {
		const merged = mergeSubscriptions(schedule, [subscriptionToA], {
			subscribing: [{ eventId: 'a', leadMinutes: 45 }],
			unsubscribing: []
		});

		expect(subscriptionOf(merged, 'a')).toEqual({ id: 'sub-a', leadMinutes: 10, queued: false });
	});
});

describe('secondsUntilActs', () => {
	function act(
		id: string,
		position: number | null,
		duration: number,
		isCurrent = false
	): ScheduleEventWithSubscription {
		return {
			type: 'event',
			id,
			number: null,
			title: id,
			durationSeconds: duration,
			is_current: isCurrent,
			isSkipped: position === null,
			nominationTitle: null,
			position,
			user_subscription: null
		};
	}

	it('sums the planned durations and changeovers from the act on stage, counted in full', () => {
		const ahead = secondsUntilActs(
			[
				act('done', 1, 60),
				act('now', 2, 120, true),
				act('skipped', null, 999),
				act('next', 3, 180),
				act('later', 4, 60)
			],
			10
		);

		expect([...ahead]).toEqual([
			['next', 130],
			['later', 320]
		]);
	});

	it('estimates nothing while no planned duration is filled in', () => {
		const ahead = secondsUntilActs(
			[act('now', 1, 0, true), act('next', 2, 0), act('later', 3, 60)],
			30
		);

		expect(ahead.size).toBe(0);
	});

	it('estimates nothing before the first act is marked current', () => {
		expect(secondsUntilActs([act('a', 1, 60), act('b', 2, 60)], 10).size).toBe(0);
	});
});
