<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query';
import { computed } from 'vue';

import { getPublicConfigOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { m } from '#lib/paraglide/messages.js';
import { eventTimeZone } from '#lib/services/eventZone.js';
const { data, isFetching, refetch } = useQuery(getPublicConfigOptions());
const zone = computed(eventTimeZone);
</script>

<template>
	<div v-if="zone && zone === data?.deployment?.timezone" :key="zone" class="space-y-4">
		<slot :zone="zone" />
	</div>
	<p v-else-if="isFetching" role="status">{{ m.common_loading() }}</p>
	<div v-else role="alert" class="form-stack">
		<p>{{ m.event_zone_unavailable() }}</p>
		<button type="button" class="secondary" @click="refetch()">{{ m.common_retry() }}</button>
	</div>
</template>
