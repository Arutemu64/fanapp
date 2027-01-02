<script setup lang="ts">
import { MapPin } from '@lucide/vue';
import { computed } from 'vue';
import { RouterLink } from 'vue-router';

import type { PublicConfigResponse } from '#lib/api/generated/index.js';

import { getDeployment } from '#lib/api/deployment.js';
import { m } from '#lib/paraglide/messages.js';
import { trackEvent } from '#lib/services/analytics.js';
import { formatEventNumber } from '#lib/utils/formatters.js';

import type { FestivalPhase } from './festivalPhase';
import type { FeaturedAct } from './stage';

import { countdown, festivalTime } from './festivalTime';
import photo from './main.webp';
import srcset from './main.webp?w=480;768;960;1440;1920&as=srcset';
const props = defineProps<{
	featured: FeaturedAct | null;
	config: PublicConfigResponse;
	phase: FestivalPhase;
	now: number;
}>();
const number = computed(() => formatEventNumber(props.featured?.event.number));
const start = computed(() =>
	festivalTime(props.config.festivalStartsAt, getDeployment(props.config)?.timezone)
);
const units = computed(() => countdown(Date.parse(props.config.festivalStartsAt) - props.now));
const mapUrl = 'https://yandex.ru/maps/?text=' + encodeURIComponent(m.home_venue_search());
</script>

<template>
	<section
		aria-labelledby="hero-heading"
		class="relative isolate flex flex-col gap-3 overflow-hidden rounded-2xl bg-primary-900 p-4 text-white shadow-sm sm:p-6"
	>
		<img
			:src="photo"
			:srcset="srcset"
			sizes="(min-width: 1024px) 960px, 100vw"
			alt=""
			width="1920"
			height="1080"
			fetchpriority="high"
			class="absolute inset-0 -z-10 size-full object-cover"
		/>
		<div
			aria-hidden="true"
			class="absolute inset-0 -z-10 bg-linear-to-t from-black/85 via-black/70 to-black/70"
		></div>
		<template v-if="phase === 'before'">
			<h2 id="hero-heading" class="text-xs font-semibold tracking-wide uppercase">
				{{ m.home_before_festival() }}
			</h2>
			<div
				class="grid max-w-md grid-cols-[repeat(auto-fit,minmax(min(3.25rem,100%),1fr))] gap-2"
				aria-hidden="true"
			>
				<div
					v-for="(unit, index) in units"
					:id="`countdown-${index}`"
					:key="index"
					class="flex flex-col items-center rounded-lg bg-black/25 px-1 py-2"
				>
					<span class="font-display text-xl leading-none font-bold tabular-nums sm:text-2xl">{{
						unit.value
					}}</span>
					<span class="mt-1 text-xs wrap-anywhere">{{ unit.label }}</span>
				</div>
			</div>
			<div>
				<p class="text-base leading-snug font-semibold">{{ start.date }}</p>
				<p class="mt-0.5 text-sm text-white/85">
					{{ m.home_festival_times({ time: start.time }) }}
				</p>
				<a
					:href="mapUrl"
					target="_blank"
					rel="noopener noreferrer"
					class="-mb-2 inline-flex min-h-11 items-center gap-1.5 text-sm font-medium underline underline-offset-4 focus-visible:outline-white"
					@click="trackEvent('outbound-link', { target: 'yandex-maps' })"
				>
					<MapPin aria-hidden="true" class="size-4 shrink-0" />{{ m.home_venue() }}
					<span class="sr-only"
						>({{ m.home_open_in_yandex_maps() }}, {{ m.guide_opens_in_new_tab() }})</span
					>
				</a>
			</div>
		</template>
		<template v-else-if="featured">
			<h2 id="hero-heading" class="text-section">
				{{ featured.live ? m.home_on_stage() : m.home_starting_soon() }}
			</h2>
			<p class="text-headline wrap-anywhere">
				<span v-if="number" class="mr-2 tabular-nums">№ {{ number }}</span
				>{{ featured.event.title }}
			</p>
			<p v-if="featured.event.nominationTitle">{{ featured.event.nominationTitle }}</p>
		</template>
		<h2 v-else-if="phase === 'during'" id="hero-heading" class="text-section">
			{{ m.home_festival_ongoing() }}
		</h2>
		<template v-else>
			<h2 id="hero-heading" class="text-section">{{ m.home_festival_finished() }}</h2>
			<p class="max-w-prose leading-relaxed text-white/85">{{ m.home_festival_farewell() }}</p>
			<RouterLink
				to="/feedback"
				class="inline-flex min-h-11 items-center self-start rounded-full bg-primary px-4 text-sm font-medium text-primary-foreground"
				>{{ m.home_leave_feedback() }}</RouterLink
			>
		</template>
	</section>
</template>
