import {
	CancelledError,
	hashKey,
	type Mutation,
	type MutationFunction,
	type QueryClient
} from '@tanstack/vue-query';

import { getApiErrorCode, gotNoApiAnswer } from '#lib/api/errors.js';
import {
	listQuestAwardsQueryKey,
	listSubscriptionsQueryKey
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import {
	awardQuestPoints,
	type AwardQuestPointsData,
	createSubscription,
	type CreateSubscriptionData,
	deleteSubscription,
	type DeleteSubscriptionData,
	type Options,
	submitFeedback,
	type SubmitFeedbackData
} from '#lib/api/generated/index.js';
import { trackEvent } from '#lib/services/analytics.js';
import { currentUserOptions, isLogoutPending } from '#lib/services/identity.js';

export const QUEUED_WRITES = {
	subscribe: ['createSubscription'],
	unsubscribe: ['deleteSubscription'],
	award: ['awardQuestPoints'],
	feedback: ['submitFeedback']
} as const;

type QueuedWriteKind = keyof typeof QUEUED_WRITES;

const KIND_BY_KEY = new Map<string, QueuedWriteKind>(
	Object.entries(QUEUED_WRITES).map(([kind, [key]]) => [key, kind as QueuedWriteKind])
);

function queuedWriteKind(mutation: Mutation): QueuedWriteKind | null {
	const [key] = mutation.options.mutationKey ?? [];
	return typeof key === 'string' ? (KIND_BY_KEY.get(key) ?? null) : null;
}

function owner(client: Pick<QueryClient, 'getQueryData'>) {
	return client.getQueryData(currentUserOptions().queryKey)?.id;
}

// Removing a TanStack mutation does not cancel a retry already sleeping in backoff.
function guarded<TData, TVariables extends object>(
	send: MutationFunction<TData, TVariables> | undefined
): MutationFunction<TData, TVariables> {
	return (variables, context) => {
		const { client, mutationKey } = context;
		const userId = owner(client);
		const pending = client.getMutationCache().find({
			mutationKey,
			status: 'pending',
			predicate: (mutation) => mutation.state.variables === variables
		});
		if (!send || !pending || !userId || isLogoutPending()) {
			throw new CancelledError({ silent: true });
		}
		return send({ ...variables, headers: { 'X-Expected-User-Id': userId } }, context);
	};
}

async function subscribe(variables: Options<CreateSubscriptionData>) {
	try {
		const { data } = await createSubscription({ ...variables, throwOnError: true });
		return data;
	} catch (error) {
		if (getApiErrorCode(error) === 'SUBSCRIPTION_ALREADY_EXISTS') return null;
		throw error;
	}
}

async function unsubscribe(variables: Options<DeleteSubscriptionData>) {
	try {
		await deleteSubscription({ ...variables, throwOnError: true });
	} catch (error) {
		if (getApiErrorCode(error) === 'SUBSCRIPTION_NOT_FOUND') return;
		throw error;
	}
}

function subscriptionScope(eventId: string) {
	return { id: `subscription:${eventId}` };
}

export function queuedSubscribeOptions(eventId: string) {
	return {
		mutationKey: QUEUED_WRITES.subscribe,
		mutationFn: guarded(subscribe),
		scope: subscriptionScope(eventId)
	};
}

export function queuedUnsubscribeOptions(eventId: string) {
	return {
		mutationKey: QUEUED_WRITES.unsubscribe,
		mutationFn: guarded(unsubscribe),
		scope: subscriptionScope(eventId)
	};
}

export function queuedAwardOptions() {
	return {
		mutationFn: guarded(
			async (variables: Options<AwardQuestPointsData>) =>
				(await awardQuestPoints({ ...variables, throwOnError: true })).data
		),
		mutationKey: QUEUED_WRITES.award
	};
}

export function queuedFeedbackOptions() {
	return {
		mutationFn: guarded(
			async (variables: Options<SubmitFeedbackData>) =>
				(await submitFeedback({ ...variables, throwOnError: true })).data
		),
		mutationKey: QUEUED_WRITES.feedback
	};
}

export function registerQueuedWrites(queryClient: QueryClient): () => void {
	const identityHash = hashKey(currentUserOptions().queryKey);
	let previousOwner = owner(queryClient);
	const stopOwnerWatch = queryClient.getQueryCache().subscribe(({ query }) => {
		if (query.queryHash !== identityHash) return;
		const nextOwner = owner(queryClient);
		if (previousOwner && previousOwner !== nextOwner) dropQueuedWrites(queryClient);
		previousOwner = nextOwner;
	});
	const queued = {
		networkMode: 'online',
		retry: (_failureCount: number, error: unknown) => gotNoApiAnswer(error)
	} as const;
	const refreshSubscriptions = () =>
		queryClient.invalidateQueries({ queryKey: listSubscriptionsQueryKey() });

	// Defaults also run for writes replayed after a reload, so the events are tracked here.
	queryClient.setMutationDefaults(QUEUED_WRITES.subscribe, {
		...queued,
		mutationFn: guarded(subscribe),
		onSuccess: () => {
			trackEvent('event-subscribe');
			return refreshSubscriptions();
		}
	});
	queryClient.setMutationDefaults(QUEUED_WRITES.unsubscribe, {
		...queued,
		mutationFn: guarded(unsubscribe),
		onSuccess: () => {
			trackEvent('event-unsubscribe');
			return refreshSubscriptions();
		}
	});
	queryClient.setMutationDefaults(QUEUED_WRITES.award, {
		...queued,
		...queuedAwardOptions(),
		onSuccess: () => queryClient.invalidateQueries({ queryKey: listQuestAwardsQueryKey() })
	});
	queryClient.setMutationDefaults(QUEUED_WRITES.feedback, {
		...queued,
		...queuedFeedbackOptions(),
		onSuccess: () => trackEvent('feedback-send')
	});
	return stopOwnerWatch;
}

export function shouldPersistMutation(mutation: Mutation): boolean {
	return mutation.state.status === 'pending' && queuedWriteKind(mutation) !== null;
}

export function isWaitingWrite(mutation: Mutation): boolean {
	return mutation.state.isPaused && shouldPersistMutation(mutation);
}

export function dropQueuedWrites(queryClient: QueryClient): void {
	const mutationCache = queryClient.getMutationCache();
	for (const mutation of mutationCache.getAll()) {
		if (queuedWriteKind(mutation) !== null && mutation.state.status === 'pending') {
			mutationCache.remove(mutation);
		}
	}
}

export function cancelQueuedSubscribe(queryClient: QueryClient, eventId: string): boolean {
	const mutationCache = queryClient.getMutationCache();
	const queued = mutationCache
		.findAll({ mutationKey: QUEUED_WRITES.subscribe })
		.find((mutation) => {
			const variables = mutation.state.variables as Options<CreateSubscriptionData> | undefined;
			const neverSent = mutation.state.isPaused && mutation.state.failureCount === 0;
			return neverSent && variables?.body.eventId === eventId;
		});
	if (!queued) return false;
	mutationCache.remove(queued);
	return true;
}

export type QueuedWriteOutcome =
	{ kind: QueuedWriteKind; ok: true } | { kind: QueuedWriteKind; ok: false; error: unknown };

export function watchQueuedWrites(
	queryClient: QueryClient,
	report: (outcome: QueuedWriteOutcome) => void
): () => void {
	const mutationCache = queryClient.getMutationCache();
	const waited = new WeakSet<Mutation>();

	function noteIfWaiting(mutation: Mutation) {
		if (isWaitingWrite(mutation)) waited.add(mutation);
	}

	for (const mutation of mutationCache.getAll()) noteIfWaiting(mutation);

	return mutationCache.subscribe((event) => {
		if (event.type === 'removed') {
			waited.delete(event.mutation as Mutation);
			return;
		}
		if (event.type !== 'added' && event.type !== 'updated') return;
		const mutation = event.mutation as Mutation;
		noteIfWaiting(mutation);
		if (event.type !== 'updated' || !waited.has(mutation)) return;

		const kind = queuedWriteKind(mutation);
		if (kind === null) return;
		if (event.action.type === 'success') report({ kind, ok: true });
		if (event.action.type === 'error') report({ kind, ok: false, error: event.action.error });
	});
}
