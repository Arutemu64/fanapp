<script lang="ts">
	import { goto } from '$app/navigation';
	import { resolve } from '$app/paths';
	import { page } from '$app/state';
	import X from '@lucide/svelte/icons/x';
	import { createQuery } from '@tanstack/svelte-query';
	import { tick } from 'svelte';
	import { prefersReducedMotion } from 'svelte/motion';

	import type {
		ScheduleEntryWithSubscription,
		ScheduleEventWithSubscription
	} from '#lib/types/schedule.js';
	import type { ReadyView } from '#lib/utils/queryView.js';

	import {
		getPublicConfigOptions,
		getScheduleOptions,
		listSubscriptionsOptions
	} from '#lib/api/generated/@tanstack/svelte-query.gen.js';
	import { useQueuedSubscriptionChanges } from '#lib/api/queuedWrite.svelte.js';
	import EmptyState from '#lib/components/EmptyState.svelte';
	import QueryState from '#lib/components/QueryState.svelte';
	import StaleDataNotice from '#lib/components/StaleDataNotice.svelte';
	import { Button } from '#lib/components/ui/button/index.js';
	import { FALLBACK_CONFIG } from '#lib/constants/festival.js';
	import { m } from '#lib/paraglide/messages.js';
	import { trackEvent } from '#lib/services/analytics.js';
	import { currentUserOptions } from '#lib/services/identity.js';
	import { reachability } from '#lib/services/reachability.js';
	import { useSearchInput } from '#lib/services/searchInput.svelte.js';
	import { queryView } from '#lib/utils/queryView.js';
	import {
		blockTitleByEventId,
		EMPTY_SCHEDULE,
		mergeSubscriptions,
		scheduleEvents,
		secondsUntilActs
	} from '#lib/utils/scheduleData.js';
	import { createSearchIndex } from '#lib/utils/search.js';

	import CurrentEventBar from './components/CurrentEventBar.svelte';
	import EventCard from './components/EventCard.svelte';
	import ScheduleBlockSection from './components/ScheduleBlockSection.svelte';
	import ScheduleNotificationsDialog from './components/ScheduleNotificationsDialog.svelte';
	import ScheduleSkeleton from './components/ScheduleSkeleton.svelte';
	import ScheduleToolbar from './components/ScheduleToolbar.svelte';
	import {
		buildScheduleFiltersQuery,
		parseScheduleFilters,
		type ScheduleFilters
	} from './scheduleFilters';
	import { buildScheduleGroups, filterScheduleGroups } from './scheduleGrouping';

	let showNotificationsDialog = $state(false);

	const userQuery = createQuery(() => currentUserOptions());
	let user = $derived(userQuery.data ?? null);

	const scheduleQuery = createQuery(() => getScheduleOptions());
	const subscriptionsQuery = createQuery(() => ({
		...listSubscriptionsOptions(),
		enabled: user !== null
	}));

	const queuedSubscriptions = useQueuedSubscriptionChanges();
	let subscriptions = $derived(user ? (subscriptionsQuery.data?.subscriptions ?? []) : []);
	let entries: ScheduleEntryWithSubscription[] = $derived(
		mergeSubscriptions(scheduleQuery.data ?? EMPTY_SCHEDULE, subscriptions, queuedSubscriptions)
	);
	let schedule: ScheduleEventWithSubscription[] = $derived(scheduleEvents(entries));
	const configQuery = createQuery(() => getPublicConfigOptions());
	let changeoverSeconds = $derived(
		(configQuery.data ?? FALLBACK_CONFIG).schedule_changeover_seconds
	);
	let secondsAhead = $derived(secondsUntilActs(schedule, changeoverSeconds));
	let scheduleView = $derived(
		queryView(scheduleQuery, {
			policy: 'cached',
			reachable: reachability.current,
			errorMessage: m.schedule_load_failed()
		})
	);

	let filters = $derived(parseScheduleFilters(page.url.searchParams));
	let showOnlySubscribed = $derived(filters.onlySubscribed);

	const searchInput = useSearchInput(
		() => filters.search,
		(search) => {
			void applyFilters({ ...filters, search });
		}
	);

	// Counts turning a filter on, not each pause in typing.
	function trackFilterChange(next: ScheduleFilters) {
		if (!filters.search && next.search.trim()) trackEvent('schedule-filter', { kind: 'search' });
		if (!filters.onlySubscribed && next.onlySubscribed) {
			trackEvent('schedule-filter', { kind: 'mine' });
		}
	}

	function applyFilters(next: ScheduleFilters) {
		trackFilterChange(next);
		return goto(resolve(`schedule${buildScheduleFiltersQuery(next)}`), {
			replace: true,
			reset: false
		});
	}

	function setScope(value: string) {
		if (value === '') return;
		searchInput.cancel();
		void applyFilters({ search: searchInput.value, onlySubscribed: value === 'subscribed' });
	}

	let currentEvent = $derived(schedule.find((event) => event.is_current) ?? null);

	let searchIndex = $derived.by(() => {
		const blockTitles = blockTitleByEventId(entries);
		return createSearchIndex(schedule, (event) => [
			event.number,
			event.title,
			blockTitles.get(event.id),
			event.nomination_title
		]);
	});

	let filtered: ScheduleEventWithSubscription[] = $derived(
		searchIndex
			.filter(searchInput.value)
			.filter((event) => !showOnlySubscribed || event.user_subscription !== null)
	);

	let isCurrentEventFiltered = $derived(
		currentEvent !== null && !filtered.some((event) => event.id === currentEvent.id)
	);

	let allGroups = $derived(buildScheduleGroups(entries));
	let groupedSchedule = $derived(filterScheduleGroups(allGroups, filtered));

	let resultsSummary = $derived(
		filtered.length === schedule.length
			? m.schedule_total_events({ count: schedule.length })
			: m.results_shown_of({ count: filtered.length, total: schedule.length })
	);

	let hasActiveFilters = $derived(showOnlySubscribed || searchInput.value.trim().length > 0);

	function resetFilters() {
		searchInput.cancel();
		searchInput.value = '';
		return applyFilters({ search: '', onlySubscribed: false });
	}

	let currentRow: HTMLDivElement | null = null;

	function registerCurrentRow(row: HTMLDivElement) {
		currentRow = row;

		return () => {
			if (currentRow === row) currentRow = null;
		};
	}

	async function scrollToCurrentEvent() {
		if (isCurrentEventFiltered) {
			await resetFilters();
			await tick();
		}

		currentRow?.scrollIntoView({
			block: 'center',
			behavior: prefersReducedMotion.current ? 'instant' : 'smooth'
		});
	}
</script>

<svelte:head>
	<title>{m.document_title({ title: m.nav_schedule() })}</title>
</svelte:head>

<QueryState view={scheduleView}>
	{#snippet loading()}
		<ScheduleSkeleton />
	{/snippet}

	{#snippet offline()}
		<EmptyState title={m.schedule_offline_title()} message={m.schedule_offline_message()} />
	{/snippet}

	{#snippet ready({ stale, cachedAt }: ReadyView<unknown>)}
		<div
			data-fill-column
			class="flex grow flex-col gap-4 pb-(--bottom-accessory-clearance) md:pb-0"
		>
			{#if stale}
				<StaleDataNotice message={m.schedule_cached_notice()} {cachedAt} />
			{/if}

			<ScheduleToolbar
				{searchInput}
				{showOnlySubscribed}
				onScopeChange={setScope}
				{resultsSummary}
				{hasActiveFilters}
				onNotifications={user ? () => (showNotificationsDialog = true) : undefined}
			/>

			<div class="flex flex-col gap-6">
				{#each groupedSchedule as node (node.key)}
					{#if node.kind === 'interlude'}
						{@render eventRow(node.event, true)}
					{:else}
						<ScheduleBlockSection block={node} {eventRow} />
					{/if}
				{:else}
					{#if hasActiveFilters}
						<EmptyState title={m.common_nothing_found()} message={m.schedule_try_other_filters()}>
							<Button variant="outline" size="sm" onclick={resetFilters}>
								<X data-icon="inline-start" />
								{m.schedule_reset_filters()}
							</Button>
						</EmptyState>
					{:else}
						<EmptyState title={m.schedule_empty_title()} message={m.schedule_empty_message()} />
					{/if}
				{/each}
			</div>

			{#if currentEvent}
				<CurrentEventBar event={currentEvent} onjump={scrollToCurrentEvent} />
			{/if}
		</div>
	{/snippet}
</QueryState>

{#if user && showNotificationsDialog}
	<ScheduleNotificationsDialog bind:open={showNotificationsDialog} {user} />
{/if}

{#snippet eventRow(event: ScheduleEventWithSubscription, interlude = false)}
	<div
		data-event-id={event.id}
		{@attach event.id === currentEvent?.id ? registerCurrentRow : undefined}
		class={[
			'scroll-mt-28 **:scroll-mt-28',
			interlude && 'overflow-clip rounded-xl border border-dashed border-border bg-muted/40'
		]}
	>
		<EventCard
			{event}
			{currentEvent}
			{user}
			secondsAhead={secondsAhead.get(event.id) ?? null}
			variant={interlude ? 'interlude' : undefined}
		/>
	</div>
{/snippet}
