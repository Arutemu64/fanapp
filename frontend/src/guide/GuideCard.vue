<script setup lang="ts">
import type { Component } from 'vue';

import { ChevronRight, ExternalLink } from '@lucide/vue';

import { m } from '#lib/paraglide/messages.js';

defineProps<{ icon: Component; title: string; description: string; external?: boolean }>();
</script>

<template>
	<span class="grid size-7 place-items-center rounded-lg bg-muted text-muted-foreground sm:size-9">
		<component :is="icon" class="size-5" aria-hidden="true" />
	</span>
	<span class="text-sm font-medium wrap-anywhere">{{ title }}</span>
	<component
		:is="external ? ExternalLink : ChevronRight"
		class="size-4 text-muted-foreground"
		aria-hidden="true"
	/>
	<span
		class="col-span-full self-start text-sm text-muted-foreground sm:col-start-2 sm:col-end-3"
		>{{ description }}</span
	>
	<span v-if="external" class="sr-only">({{ m.guide_opens_in_new_tab() }})</span>
</template>
