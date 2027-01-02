<script setup lang="ts">
import { ChevronRight } from '@lucide/vue';
import { useQuery } from '@tanstack/vue-query';
import { storeToRefs } from 'pinia';
import { computed } from 'vue';

import { getPublicConfigOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { toolsFor } from '#lib/data/tools.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';

import QueryState from '../components/QueryState.vue';
const { user, reachable } = storeToRefs(useSessionStore());
const { data: config } = useQuery(getPublicConfigOptions());
const tools = computed(() =>
	toolsFor(user.value, config.value).filter((tool) => reachable.value || tool.worksOffline)
);
</script>

<template>
	<div v-if="tools.length" class="panel divide-y">
		<RouterLink
			v-for="tool in tools"
			:key="tool.key"
			:to="`/tools/${tool.key}`"
			class="menu-row hover:bg-accent"
		>
			<component :is="tool.icon" aria-hidden="true" />
			<div class="min-w-0 flex-1">
				<strong>{{ tool.title() }}</strong>
				<p class="hint">{{ tool.description() }}</p>
			</div>
			<ChevronRight aria-hidden="true" />
		</RouterLink>
	</div>
	<p v-else-if="reachable" role="alert">{{ m.tools_forbidden() }}</p>
	<QueryState v-else :view="{ kind: 'offline' }" />
</template>
