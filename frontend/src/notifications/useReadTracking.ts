import { type QueryClient, useMutation, useQuery, useQueryClient } from '@tanstack/vue-query';
import { useDocumentVisibility } from '@vueuse/core';
import { storeToRefs } from 'pinia';
import { computed, type MaybeRefOrGetter, reactive, shallowRef, toValue, watch } from 'vue';
import { toast } from 'vue-sonner';

import {
	countUnreadNotificationsOptions,
	countUnreadNotificationsQueryKey,
	listUserNotificationsQueryKey,
	markAllNotificationsReadMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { markNotificationsRead, type NotificationResponse } from '#lib/api/generated/index.js';
import { MARK_READ_BATCH_MAX } from '#lib/constants/notifications.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';

async function invalidateInbox(queries: QueryClient) {
	void queries.invalidateQueries({
		queryKey: listUserNotificationsQueryKey(),
		refetchType: 'none'
	});
	await queries.invalidateQueries({ queryKey: countUnreadNotificationsQueryKey() });
}

async function sendReadBatches(
	ids: string[],
	requested: Set<string>,
	isSameOwner: () => boolean,
	queries: QueryClient
) {
	let markedAny = false;
	for (let start = 0; start < ids.length; start += MARK_READ_BATCH_MAX) {
		if (!isSameOwner()) return;
		const batch = ids.slice(start, start + MARK_READ_BATCH_MAX);
		const { error, response } = await markNotificationsRead({ body: { notificationIds: batch } });
		if (error || !response?.ok) {
			for (const id of batch) requested.delete(id);
		} else {
			markedAny = true;
		}
	}
	if (markedAny) await invalidateInbox(queries);
}

export function useReadTracking(
	items: MaybeRefOrGetter<readonly NotificationResponse[] | undefined>
) {
	const queries = useQueryClient();
	const { reachable, user } = storeToRefs(useSessionStore());
	const owner = user.value?.id;
	const visibility = useDocumentVisibility();
	const countOptions = countUnreadNotificationsOptions();
	const { data } = useQuery(countOptions);
	const unread = computed(() => data.value?.count ?? 0);
	const requested = new Set<string>();
	const unseen = reactive(new Set<string>());
	const opening = shallowRef(true);
	function isNew(item: NotificationResponse) {
		return !item.seenAt || unseen.has(item.id);
	}
	watch(
		() => [toValue(items), visibility.value, reachable.value] as const,
		async ([list, state, online]) => {
			if (state !== 'visible' || !online || !list) return;
			const ids = list
				.filter((item) => !item.seenAt && !requested.has(item.id))
				.map((item) => item.id);
			if (!ids.length) {
				opening.value = false;
				return;
			}
			for (const id of ids) {
				requested.add(id);
				unseen.add(id);
			}
			try {
				await sendReadBatches(ids, requested, () => owner === user.value?.id, queries);
			} finally {
				opening.value = false;
			}
		},
		{ immediate: true }
	);
	const { mutate, isPending } = useMutation({
		...markAllNotificationsReadMutation(),
		onSuccess: async () => {
			await queries.cancelQueries({ queryKey: countOptions.queryKey });
			queries.setQueryData(countOptions.queryKey, { count: 0 });
			await invalidateInbox(queries);
		}
	});
	function markAll() {
		if (!reachable.value) return;
		mutate(
			{},
			{
				onError: () => toast.error(m.notifications_mark_read_failed())
			}
		);
	}
	const showMarkAll = computed(() => !opening.value && reachable.value && unread.value > 0);
	return { isNew, unread, showMarkAll, isPending, markAll };
}
