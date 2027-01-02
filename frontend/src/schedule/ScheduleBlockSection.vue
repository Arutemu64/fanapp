<script setup lang="ts">
import type { ScheduleEventWithSubscription } from '#lib/types/schedule.js';

import type { ScheduleBlockGroup } from './scheduleGrouping';

defineProps<{
	block: ScheduleBlockGroup;
}>();

defineSlots<{
	default: (props: { event: ScheduleEventWithSubscription }) => unknown;
}>();
</script>

<template>
	<section class="flex flex-col gap-2">
		<div
			class="sticky top-16 z-20 bg-background/95 backdrop-blur-sm reduced-transparency:bg-background"
		>
			<div class="flex min-h-11 items-center justify-between gap-3 px-1">
				<h2 class="truncate font-sans text-section tracking-tight text-foreground">
					{{ block.title }}
				</h2>
				<span class="shrink-0 text-xs text-muted-foreground tabular-nums">
					{{ block.eventCount }}
				</span>
			</div>
		</div>

		<div
			v-for="nomination in block.nominations"
			:key="nomination.key"
			class="relative overflow-clip rounded-xl border border-border bg-card"
		>
			<div
				v-if="nomination.title !== null"
				class="sticky top-27 z-10 rounded-t-xl border-b border-border bg-card/95 px-3 py-2 backdrop-blur-sm"
			>
				<div class="flex items-center justify-between gap-3">
					<h3 class="min-w-0 truncate text-sm font-semibold text-foreground">
						{{ nomination.title }}
					</h3>
					<span class="shrink-0 text-xs text-muted-foreground tabular-nums">
						{{ nomination.events.length }}
					</span>
				</div>
			</div>

			<div class="divide-y divide-border">
				<template v-for="event in nomination.events" :key="event.id">
					<slot :event="event" />
				</template>
			</div>
		</div>
	</section>
</template>
