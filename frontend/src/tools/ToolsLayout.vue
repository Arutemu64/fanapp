<script setup lang="ts">
import { useQuery } from '@tanstack/vue-query';
import { useTitle } from '@vueuse/core';
import { storeToRefs } from 'pinia';
import { computed } from 'vue';
import { useRoute } from 'vue-router';

import { getPublicConfigOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { toolFor, toolsFor } from '#lib/data/tools.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';
import { isStaff } from '#lib/utils/permissions.js';

import QueryState from '../components/QueryState.vue';

const { user, reachable } = storeToRefs(useSessionStore());
const route = useRoute();
const { data: config, isFetching } = useQuery({
	...getPublicConfigOptions(),
	refetchOnMount: 'always'
});
const tool = computed(() => toolFor(route.meta.tool));
const title = computed(() =>
	route.name === 'staff-user' ? m.user_title() : (tool.value?.title() ?? m.tools_title())
);
const blocked = computed(() => !!tool.value && !tool.value.worksOffline && !reachable.value);
useTitle(() => m.document_title({ title: title.value }));
const allowed = computed(
	() =>
		isStaff(user.value) && (!tool.value || toolsFor(user.value, config.value).includes(tool.value))
);
</script>
<template>
	<div class="mx-auto max-w-2xl space-y-4 wrap-anywhere">
		<h1 class="text-headline">{{ title }}</h1>
		<p v-if="tool?.requiresQuest && !config && isFetching" role="status">
			{{ m.common_loading() }}
		</p>
		<p v-else-if="!allowed" role="alert">
			{{ isStaff(user) && tool ? tool.forbidden() : m.tools_forbidden() }}
		</p>
		<template v-else>
			<QueryState v-if="blocked" :view="{ kind: 'offline' }" />
			<!-- Keep drafts mounted during an outage. Losing permission still unmounts the tool. -->
			<div v-show="!blocked" :inert="blocked" class="space-y-4">
				<RouterView :key="route.path" />
			</div>
		</template>
	</div>
</template>
