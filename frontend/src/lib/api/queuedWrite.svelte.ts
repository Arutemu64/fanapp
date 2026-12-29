import { useMutationState } from '@tanstack/svelte-query';
import { watch } from 'runed';

import type {
	CreateSubscriptionData,
	DeleteSubscriptionData,
	Options
} from '#lib/api/generated/index.js';
import type { QueuedSubscriptionChanges } from '#lib/utils/scheduleData.js';

import { QUEUED_WRITES } from '#lib/api/writeQueue.js';

export function handOffWhenQueued(
	mutation: { readonly isPaused: boolean; reset: () => void },
	onQueued: () => void
): void {
	watch(
		() => mutation.isPaused,
		(paused) => {
			if (!paused) return;
			onQueued();
			mutation.reset();
		}
	);
}

export function useQueuedSubscriptionChanges(): QueuedSubscriptionChanges {
	const subscribing = useMutationState({
		filters: { mutationKey: QUEUED_WRITES.subscribe, status: 'pending' },
		select: (mutation) => (mutation.state.variables as Options<CreateSubscriptionData>).body
	});
	const unsubscribing = useMutationState({
		filters: { mutationKey: QUEUED_WRITES.unsubscribe, status: 'pending' },
		select: (mutation) =>
			(mutation.state.variables as Options<DeleteSubscriptionData>).path.subscriptionId
	});
	return {
		get subscribing() {
			return subscribing;
		},
		get unsubscribing() {
			return unsubscribing;
		}
	};
}
