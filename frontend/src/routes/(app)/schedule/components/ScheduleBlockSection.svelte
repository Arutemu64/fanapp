<script lang="ts">
	import type { Snippet } from 'svelte';

	import type { ScheduleEventWithSubscription } from '#lib/types/schedule.js';

	import type { ScheduleBlockGroup } from '../scheduleGrouping';

	let {
		block,
		eventRow
	}: { block: ScheduleBlockGroup; eventRow: Snippet<[ScheduleEventWithSubscription]> } = $props();
</script>

<section class="flex flex-col gap-2">
	<div
		class="sticky z-20 bg-background/95 backdrop-blur-sm transition-[top] motion-reduce:transition-none reduced-transparency:bg-background"
		style:top="var(--sticky-top, 0px)"
		style:transition-duration="var(--sticky-top-duration, 0ms)"
		style:transition-timing-function="var(--sticky-top-easing, ease-out)"
	>
		<div class="flex min-h-11 items-center justify-between gap-3 px-1">
			<h2 class="truncate font-sans text-section tracking-tight text-foreground">
				{block.title}
			</h2>
			<span class="shrink-0 text-xs text-muted-foreground tabular-nums">
				{block.eventCount}
			</span>
		</div>
	</div>

	{#each block.nominations as nomination (nomination.key)}
		<div class="relative overflow-clip rounded-xl border border-border bg-card">
			{#if nomination.title !== null}
				<div
					class="sticky z-10 rounded-t-xl border-b border-border bg-card/95 px-3 py-2 backdrop-blur-sm transition-[top] motion-reduce:transition-none"
					style:top="calc(var(--sticky-top, 0px) + 2.75rem)"
					style:transition-duration="var(--sticky-top-duration, 0ms)"
					style:transition-timing-function="var(--sticky-top-easing, ease-out)"
				>
					<div class="flex items-center justify-between gap-3">
						<h3 class="min-w-0 truncate text-sm font-semibold text-foreground">
							{nomination.title}
						</h3>
						<span class="shrink-0 text-xs text-muted-foreground tabular-nums">
							{nomination.events.length}
						</span>
					</div>
				</div>
			{/if}

			<div class="divide-y divide-border">
				{#each nomination.events as event (event.id)}
					{@render eventRow(event)}
				{/each}
			</div>
		</div>
	{/each}
</section>
