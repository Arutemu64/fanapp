<script setup lang="ts">
import { ArrowRight, BellRing } from '@lucide/vue';
import { computed } from 'vue';

import { m } from '#lib/paraglide/messages.js';
import { formatEventNumber, formatUntil } from '#lib/utils/formatters.js';

import NumberBadge from '../components/NumberBadge.vue';
import { actsUntil, type StageSnapshot } from './stage';

const { stage } = defineProps<{ stage: StageSnapshot }>();
const rows = computed(() => {
	const events = stage.nextSubscribed ? [...stage.upNext, stage.nextSubscribed] : stage.upNext;
	return events.map((event) => {
		const later = event === stage.nextSubscribed;
		const distance = later ? actsUntil(event, stage.current) : null;
		return {
			event,
			later,
			number: formatEventNumber(event.number),
			until:
				distance !== null && distance > 0
					? formatUntil(distance, stage.secondsAhead.get(event.id) ?? 0)
					: null
		};
	});
});
</script>

<template>
	<section aria-labelledby="next-heading" class="panel space-y-3 p-4">
		<div class="flex flex-wrap items-center justify-between gap-2">
			<h2 id="next-heading" class="text-section">{{ m.home_next() }}</h2>
			<RouterLink to="/schedule" class="quiet"
				>{{ m.home_full_schedule() }}<ArrowRight aria-hidden="true"
			/></RouterLink>
		</div>
		<p v-if="!rows.length" class="hint">{{ m.home_last_event() }}</p>
		<ol v-else class="space-y-3">
			<li v-for="{ event, number, later, until } in rows" :key="event.id">
				<h3 v-if="later" class="hint mb-2 border-t pt-3">{{ m.home_from_subscriptions() }}</h3>
				<div class="flex items-center gap-3">
					<NumberBadge v-if="number" :number />
					<div class="min-w-0 flex-1 wrap-anywhere">
						<strong>{{ event.title }}</strong>
						<p v-if="event.nominationTitle" class="hint">{{ event.nominationTitle }}</p>
						<p v-if="until" class="hint">{{ until }}</p>
					</div>
					<template v-if="event.user_subscription"
						><BellRing class="size-5 text-primary" aria-hidden="true" /><span class="sr-only">{{
							m.home_has_subscription()
						}}</span></template
					>
				</div>
			</li>
		</ol>
	</section>
</template>
