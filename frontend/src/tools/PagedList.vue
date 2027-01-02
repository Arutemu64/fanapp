<script setup lang="ts">
import { storeToRefs } from 'pinia';
import { useTemplateRef } from 'vue';

import { useSessionStore } from '#lib/stores/session.js';

import LoadMoreButton from '../components/LoadMoreButton.vue';
defineProps<{
	query: {
		hasNextPage: boolean;
		isFetching: boolean;
		isFetchingNextPage: boolean;
		fetchNextPage: () => Promise<{ isFetchNextPageError: boolean; hasNextPage: boolean }>;
	};
	errorMessage: string;
}>();
const { reachable } = storeToRefs(useSessionStore());
const list = useTemplateRef('list');
</script>
<template>
	<ul ref="list" class="panel divide-y">
		<slot />
	</ul>
	<LoadMoreButton
		v-if="reachable"
		:list="list"
		:has-next-page="query.hasNextPage"
		:is-fetching="query.isFetching"
		:is-fetching-next-page="query.isFetchingNextPage"
		:fetch-next-page="() => query.fetchNextPage()"
		:error-message="errorMessage"
	/>
</template>
