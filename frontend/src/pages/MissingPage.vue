<script setup lang="ts">
import { useTitle } from '@vueuse/core';
import { computed } from 'vue';
import { RouterLink, useRoute } from 'vue-router';

import { m } from '#lib/paraglide/messages.js';
const { manageTitle = true } = defineProps<{ manageTitle?: boolean }>();
const route = useRoute();
const pending = computed(() => ['/voting', '/feedback'].includes(route.path));
const title = computed(() => (pending.value ? m.section_unavailable() : m.error_title_not_found()));
if (manageTitle) useTitle(() => m.document_title({ title: title.value }));
</script>

<template>
	<div class="mx-auto max-w-md rounded-2xl border bg-card p-6 text-center">
		<h1 class="text-section">{{ title }}</h1>
		<p v-if="!pending" class="mt-2 text-muted-foreground">{{ m.error_state_not_found() }}</p>
		<RouterLink
			to="/"
			class="mt-4 inline-flex min-h-11 items-center rounded-full bg-primary px-5 text-primary-foreground"
			>{{ m.common_to_home() }}</RouterLink
		>
	</div>
</template>
