<script setup lang="ts">
import { computed } from 'vue';

import type { MessagePart } from '#lib/paraglide/runtime.js';

const props = defineProps<{ parts: readonly MessagePart[] }>();

interface Segment {
	tag: string | null;
	text: string;
}

const segments = computed<Segment[]>(() => {
	const result: Segment[] = [];
	let currentTag: string | null = null;
	for (const part of props.parts) {
		if (part.type === 'markup-start') {
			currentTag = part.name;
		} else if (part.type === 'markup-end') {
			currentTag = null;
		} else if (part.type === 'text') {
			result.push({ tag: currentTag, text: part.value });
		}
	}
	return result;
});
</script>

<template>
	<template v-for="(segment, index) in segments" :key="index">
		<slot v-if="segment.tag && $slots[segment.tag]" :name="segment.tag" :text="segment.text">{{
			segment.text
		}}</slot>
		<template v-else>{{ segment.text }}</template>
	</template>
</template>
