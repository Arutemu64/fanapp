<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query';
import { computed, proxyRefs } from 'vue';

import { listSyncSourcesOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { m } from '#lib/paraglide/messages.js';

import QueryState from '../../components/QueryState.vue';
import SyncSource from './SyncSource.vue';
const { tickets = false } = defineProps<{ tickets?: boolean }>();
const query = proxyRefs(useQuery(listSyncSourcesOptions()));
const view = useQueryView(query, m.sync_load_failed());
const sources = computed(
	() => query.data?.sources.filter((source) => (source.source === 'tcloud') === tickets) ?? []
);
</script>
<template>
	<p v-if="!tickets">{{ m.sync_description() }}</p>
	<QueryState :view="view">
		<p v-if="!sources.length" class="hint">{{ m.sync_not_configured() }}</p>
		<SyncSource v-for="source in sources" :key="source.source" :source="source" />
	</QueryState>
</template>
