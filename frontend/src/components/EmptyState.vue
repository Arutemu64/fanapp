<script setup lang="ts">
import type { Component } from 'vue';

defineProps<{
	title?: string;
	message: string;
	icon?: Component;
}>();
</script>

<template>
	<div class="panel flex flex-col items-center gap-2 p-6 text-center">
		<component :is="icon" v-if="icon" class="size-8 text-muted-foreground" aria-hidden="true" />
		<h2 v-if="title" class="text-section">{{ title }}</h2>
		<p class="text-sm leading-relaxed text-muted-foreground">{{ message }}</p>
		<div v-if="$slots.default" class="mt-2">
			<slot />
		</div>
	</div>
</template>
