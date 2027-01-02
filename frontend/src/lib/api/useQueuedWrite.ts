import { useMutationState } from '@tanstack/vue-query';
import { whenever } from '@vueuse/core';
import { computed, type ComputedRef, type Ref } from 'vue';

import type {
	CreateSubscriptionData,
	DeleteSubscriptionData,
	Options
} from '#lib/api/generated/index.js';
import type { QueuedSubscriptionChanges } from '#lib/utils/scheduleData.js';

import { QUEUED_WRITES } from '#lib/api/writeQueue.js';

export function handOffWhenQueued(
	mutation: { isPaused: Readonly<Ref<boolean>>; reset: () => void },
	onQueued: () => void
): void {
	whenever(mutation.isPaused, () => {
		onQueued();
		mutation.reset();
	});
}

export function useQueuedSubscriptionChanges(): ComputedRef<QueuedSubscriptionChanges> {
	const subscribing = useMutationState({
		filters: { mutationKey: QUEUED_WRITES.subscribe, status: 'pending' },
		select: (mutation) => (mutation.state.variables as Options<CreateSubscriptionData>).body
	});
	const unsubscribing = useMutationState({
		filters: { mutationKey: QUEUED_WRITES.unsubscribe, status: 'pending' },
		select: (mutation) =>
			(mutation.state.variables as Options<DeleteSubscriptionData>).path.subscriptionId
	});
	return computed(() => ({
		subscribing: subscribing.value,
		unsubscribing: unsubscribing.value
	}));
}
