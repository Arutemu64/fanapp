<script lang="ts">
	import { createMutation, createQuery, useQueryClient } from '@tanstack/svelte-query';
	import { v7 as uuidv7 } from 'uuid';

	import type {
		SyncRunResponse,
		SyncRunStatus,
		SyncSource,
		SyncSourceStatusResponse
	} from '#lib/api/generated/index.js';

	import { gotNoApiAnswer } from '#lib/api/errors.js';
	import {
		getSyncRunOptions,
		listSyncSourcesQueryKey,
		requestSyncMutation
	} from '#lib/api/generated/@tanstack/svelte-query.gen.js';
	import { Badge } from '#lib/components/ui/badge/index.js';
	import { Button } from '#lib/components/ui/button/index.js';
	import * as Card from '#lib/components/ui/card/index.js';
	import { Spinner } from '#lib/components/ui/spinner/index.js';
	import { m } from '#lib/paraglide/messages.js';
	import { getToastService } from '#lib/services/toasts.svelte.js';
	import { formatFestivalDateTime } from '#lib/utils/formatters.js';

	import SyncRunDetails from './SyncRunDetails.svelte';

	interface Props {
		source: SyncSourceStatusResponse;
	}

	let { source }: Props = $props();

	const toastService = getToastService();
	const queryClient = useQueryClient();

	let requestId = uuidv7();

	function refreshSources() {
		return queryClient.invalidateQueries({ queryKey: listSyncSourcesQueryKey() });
	}

	const syncMutation = createMutation(() => ({
		...requestSyncMutation(),
		onSuccess: () => {
			requestId = uuidv7();
		},
		onError: (error) => {
			if (!gotNoApiAnswer(error)) requestId = uuidv7();
			toastService.error(error);
		},
		onSettled: refreshSources
	}));

	const SOURCE_LABELS: Record<SyncSource, string> = {
		cosplay2: 'Cosplay2',
		tcloud: 'TicketsCloud'
	};

	const SOURCE_DESCRIPTIONS: Record<SyncSource, string> = {
		cosplay2: m.sync_source_cosplay(),
		tcloud: m.sync_source_tickets()
	};

	const STATUS_LABELS: Record<SyncRunStatus, string> = {
		pending: m.status_queued(),
		running: m.status_running(),
		finished: m.status_done(),
		failed: m.status_error()
	};

	function isActive(run: SyncRunResponse | null | undefined) {
		return run?.status === 'pending' || run?.status === 'running';
	}

	let latest = $derived.by(() => {
		const accepted = syncMutation.data;
		if (
			accepted &&
			(!source.lastRun || Date.parse(accepted.createdAt) > Date.parse(source.lastRun.createdAt))
		) {
			return accepted;
		}
		return source.lastRun;
	});

	const INITIAL_POLL_MS = 5000;
	const MAX_POLL_MS = 30000;
	const runQuery = createQuery(() => ({
		...getSyncRunOptions({ path: { id: latest?.id ?? '' } }),
		enabled: isActive(latest),
		refetchOnReconnect: 'always' as const,
		refetchInterval: (query) => {
			if (query.state.data?.finishedAt) return false;
			return Math.min(
				INITIAL_POLL_MS * 2 ** Math.max(0, query.state.dataUpdateCount - 1),
				MAX_POLL_MS
			);
		},
		meta: { quietRefetchErrors: true }
	}));

	let lastRun = $derived(
		isActive(latest) && runQuery.data?.id === latest?.id ? (runQuery.data ?? latest) : latest
	);
	let active = $derived(isActive(lastRun));
	let busy = $derived(syncMutation.isPending || active);

	$effect(() => {
		if (isActive(latest) && lastRun?.finishedAt) void refreshSources();
	});

	function requestSync() {
		if (source.recentRuns.some((run) => run.id === requestId)) requestId = uuidv7();
		syncMutation.mutate({ path: { source: source.source }, query: { requestId } });
	}
</script>

<Card.Root class="w-full max-w-none p-4 sm:p-6">
	<div>
		<div class="flex flex-wrap items-center justify-between gap-3">
			<h2 class="text-section text-foreground">
				{SOURCE_LABELS[source.source]}
			</h2>
			{#if lastRun}
				<Badge
					role="status"
					variant={lastRun.status === 'failed' ? 'destructive' : 'outline'}
					class={[
						'shrink-0',
						lastRun.status === 'finished' && 'border-success/30 bg-success/10 text-success',
						active && 'border-info/30 bg-info/10 text-info'
					]}
				>
					{STATUS_LABELS[lastRun.status]}
				</Badge>
			{/if}
		</div>
		<p class="mt-1 text-sm text-muted-foreground">
			{SOURCE_DESCRIPTIONS[source.source]}
		</p>
	</div>

	<div class="grid gap-2 text-sm text-muted-foreground">
		{#if lastRun?.status !== 'finished'}
			<p>
				{source.lastSuccessAt
					? m.sync_last_run({ when: formatFestivalDateTime(source.lastSuccessAt) })
					: m.sync_never_run()}
			</p>
		{/if}
		{#if lastRun}
			<SyncRunDetails run={lastRun} />
		{/if}
	</div>

	<div>
		{#if source.available}
			<Button type="button" class="w-full sm:w-auto" disabled={busy} onclick={requestSync}>
				{#if busy}
					<Spinner data-icon="inline-start" />
					{lastRun?.status === 'pending' ? m.status_queued() : m.sync_running()}
				{:else}
					{lastRun?.status === 'failed' ? m.sync_retry() : m.sync_action()}
				{/if}
			</Button>
		{:else}
			<p class="text-sm text-muted-foreground">{m.sync_not_configured()}</p>
		{/if}
	</div>
	{#if source.recentRuns.length > 1}
		<details class="border-t text-sm">
			<summary class="cursor-pointer py-3 font-medium">{m.sync_history()}</summary>
			<ol class="divide-y">
				{#each source.recentRuns.slice(1) as run (run.id)}
					<li class="grid gap-1 py-3 text-muted-foreground">
						<span class="font-medium text-foreground">{STATUS_LABELS[run.status]}</span>
						<SyncRunDetails {run} />
					</li>
				{/each}
			</ol>
		</details>
	{/if}
</Card.Root>
