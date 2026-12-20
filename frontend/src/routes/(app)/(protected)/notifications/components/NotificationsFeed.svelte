<script lang="ts">
	import { resolve } from '$app/paths';
	import Bell from '@lucide/svelte/icons/bell';
	import Settings from '@lucide/svelte/icons/settings';
	import { createInfiniteQuery } from '@tanstack/svelte-query';
	import { onMount } from 'svelte';

	import type { NotificationResponse } from '#lib/api/generated/index.js';

	import { notificationsFeedOptions } from '#lib/api/offlineQueries.js';
	import EmptyState from '#lib/components/EmptyState.svelte';
	import LoadMoreButton from '#lib/components/LoadMoreButton.svelte';
	import QueryState from '#lib/components/QueryState.svelte';
	import SectionIntro from '#lib/components/SectionIntro.svelte';
	import { Button } from '#lib/components/ui/button/index.js';
	import { m } from '#lib/paraglide/messages.js';
	import { getEventsClient } from '#lib/services/events.svelte.js';
	import { minuteClock } from '#lib/services/minuteClock.js';
	import { reachability } from '#lib/services/reachability.js';
	import { queryView } from '#lib/utils/queryView.js';

	import { groupByDay } from '../groupByDay.js';
	import { useNotificationReadTracking } from '../notificationReadTracking.svelte.js';
	import NotificationListItem from './NotificationListItem.svelte';
	import NotificationsSkeleton from './NotificationsSkeleton.svelte';

	const eventsClient = getEventsClient();

	const notificationsQuery = createInfiniteQuery(() => notificationsFeedOptions());

	let notifications = $derived(
		notificationsQuery.data?.pages.flatMap((page) => page.notifications) ?? []
	);
	let dayGroups = $derived(groupByDay(notifications, minuteClock.now));

	let notificationsView = $derived(
		queryView(notificationsQuery, {
			policy: 'cached',
			reachable: reachability.current,
			errorMessage: m.notifications_load_failed()
		})
	);

	let liveAnnouncement = $state('');

	const tracking = useNotificationReadTracking(() =>
		notificationsQuery.data === undefined ? undefined : notifications
	);
	let newCount = $derived(notifications.filter(tracking.isNew).length);
	let listElement = $state<HTMLElement>();

	function announceNotification(notification: NotificationResponse) {
		liveAnnouncement = m.notifications_announce_new({ title: notification.title });
	}

	onMount(() => {
		eventsClient.on('notification_created', announceNotification);
		return () => {
			eventsClient.off('notification_created', announceNotification);
		};
	});
</script>

<p class="sr-only" aria-live="polite" aria-atomic="true">{liveAnnouncement}</p>

<QueryState view={notificationsView}>
	{#snippet loading()}
		<NotificationsSkeleton />
	{/snippet}

	{#snippet offline()}
		<EmptyState
			title={m.notifications_offline_title()}
			message={m.notifications_offline_message()}
		/>
	{/snippet}

	{#snippet ready()}
		{#if notifications.length === 0}
			<EmptyState
				icon={Bell}
				title={m.notifications_empty_title()}
				message={m.notifications_empty_message()}
			>
				<Button variant="outline" href={resolve('profile/notifications')}>
					<Settings data-icon="inline-start" />
					{m.notifications_configure()}
				</Button>
			</EmptyState>
		{:else}
			<SectionIntro>
				<div class="flex flex-wrap items-center justify-between gap-x-3 gap-y-1">
					<p class="text-sm text-muted-foreground">
						{#if newCount > 0}
							{m.notifications_new_count({ count: newCount })}
						{:else if tracking.unreadCount === 0}
							{m.notifications_all_read()}
						{/if}
					</p>
					<div class="-me-3 flex items-center">
						{#if tracking.showMarkAll}
							<Button
								variant="ghost"
								size="sm"
								onclick={tracking.markAllRead}
								disabled={tracking.pending}
							>
								{m.notifications_mark_all_read()}
							</Button>
						{/if}
						<Button variant="ghost" size="sm" href={resolve('profile/notifications')}>
							<Settings data-icon="inline-start" />
							{m.notifications_settings()}
						</Button>
					</div>
				</div>
			</SectionIntro>

			<div bind:this={listElement} class="flex flex-col gap-6">
				{#each dayGroups as group (group.key)}
					<section aria-labelledby="notifications-day-{group.key}">
						<h2
							id="notifications-day-{group.key}"
							class="mb-2 text-sm font-semibold text-muted-foreground"
						>
							{group.heading}
						</h2>
						<ul class="flex flex-col gap-3">
							{#each group.items as notification (notification.id)}
								<li
									data-notification-id={notification.id}
									tabindex="-1"
									class="rounded-xl outline-none focus-visible:ring-2 focus-visible:ring-ring"
								>
									<NotificationListItem {notification} isNew={tracking.isNew(notification)} />
								</li>
							{/each}
						</ul>
					</section>
				{/each}
			</div>

			<LoadMoreButton
				query={notificationsQuery}
				list={listElement}
				itemSelector="[data-notification-id]"
				errorMessage={m.notifications_load_failed()}
			/>
		{/if}
	{/snippet}
</QueryState>
