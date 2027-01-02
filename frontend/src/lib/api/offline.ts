import { persistQueryClient } from '@tanstack/query-persist-client-core';
import { onlineManager, type QueryClient } from '@tanstack/vue-query';
import { toast } from 'vue-sonner';

import { m } from '#lib/paraglide/messages.js';
import { currentUserOptions, isLogoutPending } from '#lib/services/identity.js';

import { getApiErrorDetail } from './errors';
import {
	CACHE_MAX_AGE_MS,
	isOfflineQuery,
	isPublicQuery,
	OFFLINE_QUERY_KEYS,
	QUERY_CACHE_BUSTER
} from './offlineQueries';
import { createIdbPersister } from './queryPersister';
import {
	type QueuedWriteOutcome,
	registerQueuedWrites,
	shouldPersistMutation,
	watchQueuedWrites
} from './writeQueue';

const messages = {
	subscribe: { sent: m.subscribe_done, failed: m.subscribe_failed },
	unsubscribe: { sent: m.unsubscribe_done, failed: m.unsubscribe_failed },
	award: { sent: m.quest_tool_award_sent, failed: m.quest_tool_award_failed },
	feedback: { sent: m.feedback_sent, failed: m.feedback_send_failed }
};
function report(outcome: QueuedWriteOutcome) {
	const copy = messages[outcome.kind];
	if (outcome.ok) return toast.success(copy.sent());
	const detail = getApiErrorDetail(outcome.error);
	toast.error(detail ? m.queued_write_failed({ action: copy.failed(), detail }) : copy.failed());
}

export async function restoreOffline(queryClient: QueryClient, persister = createIdbPersister()) {
	// Browser events must not resume a restored write before the cookie is checked.
	onlineManager.setEventListener(() => () => {});
	onlineManager.setOnline(false);
	for (const queryKey of OFFLINE_QUERY_KEYS)
		queryClient.setQueryDefaults(queryKey, { gcTime: CACHE_MAX_AGE_MS });
	const stopOwnerWatch = registerQueuedWrites(queryClient);
	const [stop, restored] = persistQueryClient({
		queryClient,
		persister,
		buster: QUERY_CACHE_BUSTER,
		maxAge: CACHE_MAX_AGE_MS,
		dehydrateOptions: {
			shouldDehydrateQuery: (q) => q.state.data !== undefined && isOfflineQuery(q.queryKey),
			shouldDehydrateMutation: shouldPersistMutation
		}
	});
	await restored.catch(() => {});
	const owner = queryClient.getQueryData(currentUserOptions().queryKey);
	if (!owner?.id || isLogoutPending()) {
		queryClient.getMutationCache().clear();
		queryClient.removeQueries({ predicate: (q) => !isPublicQuery(q.queryHash) });
		if (isLogoutPending()) queryClient.setQueryData(currentUserOptions().queryKey, null);
	}
	const unsubscribe = watchQueuedWrites(queryClient, report);
	return {
		flush: persister.flush,
		dispose() {
			stop();
			stopOwnerWatch();
			unsubscribe();
			persister.flush();
		}
	};
}

export async function resetOffline(queries: QueryClient) {
	queries.clear();
	try {
		await createIdbPersister().removeClient();
		const registration =
			'serviceWorker' in navigator ? await navigator.serviceWorker.getRegistration() : undefined;
		if (registration?.active?.scriptURL === location.origin + '/service-worker.js')
			await registration.unregister();
		if ('caches' in window) {
			const names = (await caches.keys()).filter((name) => name.startsWith('fanfan-vue-'));
			await Promise.all(names.map((name) => caches.delete(name)));
		}
	} finally {
		location.reload();
	}
}
