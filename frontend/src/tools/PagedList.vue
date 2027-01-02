<script setup lang="ts">
import { storeToRefs } from 'pinia';
import { type MaybeRef, toValue, useTemplateRef } from 'vue';

import { useSessionStore } from '#lib/stores/session.js';

import LoadMoreButton from '../components/LoadMoreButton.vue';

const { query, errorMessage } = defineProps<{
	query: {
		hasNextPage: MaybeRef<boolean>;
		isFetching: MaybeRef<boolean>;
		isFetchingNextPage: MaybeRef<boolean>;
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
		:has-next-page="toValue(query.hasNextPage)"
		:is-fetching="toValue(query.isFetching)"
		:is-fetching-next-page="toValue(query.isFetchingNextPage)"
		:fetch-next-page="() => query.fetchNextPage()"
		:error-message="errorMessage"
	/>
</template>
