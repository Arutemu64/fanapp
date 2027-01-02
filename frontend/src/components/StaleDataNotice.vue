<script setup lang="ts">
import { Clock } from '@lucide/vue';
import { storeToRefs } from 'pinia';
import { computed } from 'vue';

import { useMinuteClock } from '#lib/composables/useMinuteClock.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';
import { formatSyncedAt } from '#lib/utils/formatters.js';

const { message = m.stale_data_default(), cachedAt } = defineProps<{
	message?: string;
	cachedAt: number;
}>();

const LOUD_AFTER_MS = 30 * 60 * 1000;
const { reachable } = storeToRefs(useSessionStore());
const now = useMinuteClock();

const loud = computed(() => now.value - cachedAt >= LOUD_AFTER_MS);
const nextStep = computed(() =>
	reachable.value ? m.stale_data_retry_later() : m.stale_data_refresh_on_reconnect()
);
const syncedLabel = computed(() => formatSyncedAt(cachedAt, now.value));
</script>

<template>
	<div
		v-if="loud"
		role="status"
		class="flex items-start gap-2.5 rounded-xl border border-warning/30 bg-warning/10 p-3.5 text-sm text-warning"
	>
		<Clock class="mt-0.5 size-4 shrink-0" aria-hidden="true" />
		<div>
			<p>{{ message }} {{ nextStep }}</p>
			<span class="mt-0.5 block text-xs opacity-80">{{
				m.stale_data_synced({ syncedLabel })
			}}</span>
		</div>
	</div>
	<p v-else class="flex items-center gap-1.5 text-xs text-muted-foreground">
		<Clock class="size-3.5 shrink-0" aria-hidden="true" />
		{{ m.stale_data_updated({ syncedLabel }) }}
	</p>
</template>
