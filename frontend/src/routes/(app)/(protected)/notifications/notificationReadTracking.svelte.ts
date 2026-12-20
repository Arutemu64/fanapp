import { createMutation, createQuery, useQueryClient } from '@tanstack/svelte-query';
import { SvelteSet } from 'svelte/reactivity';

import type { NotificationResponse } from '#lib/api/generated/index.js';

import {
	countUnreadNotificationsOptions,
	countUnreadNotificationsQueryKey,
	listUserNotificationsQueryKey,
	markAllNotificationsReadMutation
} from '#lib/api/generated/@tanstack/svelte-query.gen.js';
import { markNotificationsRead } from '#lib/api/generated/index.js';
import { MARK_READ_BATCH_MAX } from '#lib/constants/notifications.js';
import { m } from '#lib/paraglide/messages.js';
import { documentVisibility } from '#lib/services/documentVisibility.js';
import { getToastService } from '#lib/services/toasts.svelte.js';

type NotificationId = NotificationResponse['id'];

async function markRead(
	ids: NotificationId[],
	requestedReadIds: Set<NotificationId>,
	queryClient: ReturnType<typeof useQueryClient>
) {
	let markedAny = false;
	for (let start = 0; start < ids.length; start += MARK_READ_BATCH_MAX) {
		const batch = ids.slice(start, start + MARK_READ_BATCH_MAX);
		const { error, response } = await markNotificationsRead({
			body: { notificationIds: batch }
		});
		if (error || !response?.ok) {
			for (const id of batch) {
				requestedReadIds.delete(id);
			}
		} else {
			markedAny = true;
		}
	}
	if (!markedAny) return;

	await queryClient.invalidateQueries({ queryKey: countUnreadNotificationsQueryKey() });
	void queryClient.invalidateQueries({
		queryKey: listUserNotificationsQueryKey(),
		refetchType: 'none'
	});
}

export function useNotificationReadTracking(read: () => NotificationResponse[] | undefined) {
	const queryClient = useQueryClient();
	const toastService = getToastService();
	const unreadQuery = createQuery(() => countUnreadNotificationsOptions());
	let unreadCount = $derived(unreadQuery.data?.count ?? 0);
	const unseenOnArrival = new SvelteSet<NotificationResponse['id']>();

	function isNew(notification: NotificationResponse): boolean {
		return !notification.seenAt || unseenOnArrival.has(notification.id);
	}

	// Failed batches release their IDs for the next feed or visibility change.
	// eslint-disable-next-line svelte/prefer-svelte-reactivity -- tracking requests must not retrigger the effect
	const requestedReadIds = new Set<NotificationId>();
	let openingReadSettled = $state(false);
	$effect(() => {
		if (!documentVisibility.current) return;
		const notifications = read();
		if (!notifications) return;

		const unseenIds = notifications
			.filter((notification) => !notification.seenAt && !requestedReadIds.has(notification.id))
			.map((notification) => notification.id);

		if (unseenIds.length === 0) {
			openingReadSettled = true;
			return;
		}

		for (const id of unseenIds) {
			requestedReadIds.add(id);
			unseenOnArrival.add(id);
		}
		void markRead(unseenIds, requestedReadIds, queryClient).finally(() => {
			openingReadSettled = true;
		});
	});

	const markAllReadMutation = createMutation(() => ({
		...markAllNotificationsReadMutation(),
		onSuccess: async () => {
			const queryKey = countUnreadNotificationsQueryKey();
			await queryClient.cancelQueries({ queryKey });
			queryClient.setQueryData(queryKey, { count: 0 });
			await queryClient.invalidateQueries({ queryKey });
		}
	}));
	return {
		isNew,
		get unreadCount() {
			return unreadCount;
		},
		get showMarkAll() {
			return openingReadSettled && unreadCount > 0;
		},
		get pending() {
			return markAllReadMutation.isPending;
		},
		markAllRead: () => {
			markAllReadMutation.mutate(
				{},
				{ onError: (error) => toastService.error(error, m.notifications_mark_read_failed()) }
			);
		}
	};
}
