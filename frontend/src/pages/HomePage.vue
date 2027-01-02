<script setup lang="ts">
import { useTitle } from '@vueuse/core';

import { m } from '#lib/paraglide/messages.js';

import GuideSections from '../guide/GuideSections.vue';
import ContactLinks from '../home/ContactLinks.vue';
import FestivalOverview from '../home/FestivalOverview.vue';
import { useFestival } from '../home/useFestival';

useTitle(m.app_name());
const { now, phase, view, retry } = useFestival();
</script>
<template>
	<div class="flex flex-col gap-10">
		<template v-if="view.kind === 'ready' && phase">
			<FestivalOverview :config="view.data" :phase="phase" :now="now" />
			<p
				v-if="view.stale"
				role="status"
				class="rounded-xl border border-warning/30 bg-warning/10 p-4 text-warning"
			>
				{{ m.home_config_stale() }}
			</p>
		</template>
		<div
			v-else-if="view.kind === 'loading'"
			role="status"
			class="h-56 animate-pulse rounded-2xl bg-muted"
		>
			<span class="sr-only">{{ m.common_loading() }}</span>
		</div>
		<div
			v-else-if="view.kind === 'error' || view.kind === 'offline'"
			role="alert"
			class="flex flex-col items-center gap-3 rounded-2xl border bg-card p-5 text-center"
		>
			<p>{{ view.kind === 'error' ? view.message : m.error_connection_failed() }}</p>
			<p
				v-if="view.kind === 'error' && view.errorId"
				class="text-sm wrap-anywhere text-muted-foreground"
			>
				{{ m.error_state_code_label() }} {{ view.errorId }}
			</p>
			<button
				v-if="view.kind === 'error'"
				type="button"
				class="min-h-11 rounded-full bg-primary px-5 font-medium text-primary-foreground hover:bg-primary/90"
				@click="retry"
			>
				{{ m.common_retry() }}
			</button>
		</div>
		<GuideSections v-if="phase !== 'after'" :show-tickets="phase === 'before'" />
		<ContactLinks />
	</div>
</template>
