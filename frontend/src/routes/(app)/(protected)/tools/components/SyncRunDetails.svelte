<script lang="ts">
	import type { SyncRunResponse, SyncTrigger } from '#lib/api/generated/index.js';

	import { m } from '#lib/paraglide/messages.js';
	import { formatDuration, formatFestivalDateTime } from '#lib/utils/formatters.js';

	let { run }: { run: SyncRunResponse } = $props();

	const triggers: Record<SyncTrigger, string> = {
		scheduled: m.sync_scheduled(),
		manual: m.sync_manual(),
		cli: m.sync_cli()
	};

	let now = $state(Date.now());
	$effect(() => {
		if (run.status !== 'running') return;
		const timer = setInterval(() => (now = Date.now()), 1000);
		return () => clearInterval(timer);
	});
	let end = $derived(run.finishedAt ? Date.parse(run.finishedAt) : now);
</script>

<p>
	{#if run.trigger}{triggers[run.trigger]} ·
	{/if}
	{#if run.status === 'pending'}
		{m.sync_queued_at({ when: formatFestivalDateTime(run.createdAt) })}
	{:else if run.status === 'finished' && run.finishedAt}
		{formatFestivalDateTime(run.finishedAt)}
	{:else}
		{formatFestivalDateTime(run.startedAt ?? run.createdAt)}
	{/if}
</p>
{#if run.startedAt}
	<p>{m.sync_duration({ duration: formatDuration((end - Date.parse(run.startedAt)) / 1000) })}</p>
{/if}
{#if run.result}
	<p class="text-foreground">{run.result}</p>
{:else if run.newTickets !== null && run.revokedTickets !== null}
	<p class="text-foreground">
		{m.sync_partial({ added: run.newTickets, revoked: run.revokedTickets })}
	</p>
{/if}
{#if run.error}
	<p class="text-destructive">{run.error}</p>
{/if}
