<script setup lang="ts">
import { DialogRoot } from 'reka-ui';

import DialogContent from './DialogContent.vue';

const open = defineModel<boolean>('open', { default: false });

defineProps<{
	title: string;
	description: string;
}>();
</script>

<template>
	<DialogRoot v-model:open="open">
		<DialogContent :title="title" :description="description">
			<slot />
		</DialogContent>
	</DialogRoot>
</template>
