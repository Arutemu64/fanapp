<script setup lang="ts" generic="T">
import { CloudOff } from '@lucide/vue';

import type { QueryView } from '#lib/utils/queryView.js';

import { m } from '#lib/paraglide/messages.js';

import EmptyState from './EmptyState.vue';

defineProps<{
	view: QueryView<T>;
}>();
</script>

<template>
	<template v-if="view.kind === 'offline'">
		<slot v-if="$slots.offline" name="offline" />
		<EmptyState
			v-else
			:icon="CloudOff"
			:title="m.offline_unavailable_title()"
			:message="m.offline_unavailable_message()"
		/>
	</template>
	<template v-else-if="view.kind === 'loading'">
		<slot name="loading">
			<p role="status" class="hint py-8 text-center">{{ m.common_loading() }}</p>
		</slot>
	</template>
	<div
		v-else-if="view.kind === 'error'"
		role="alert"
		class="panel flex flex-col items-center gap-3 p-5 text-center"
	>
		<p>{{ view.message }}</p>
		<p v-if="view.errorId" class="text-sm wrap-anywhere text-muted-foreground">
			{{ m.error_state_code_label() }} {{ view.errorId }}
		</p>
		<button
			type="button"
			class="min-h-11 rounded-full bg-primary px-5 font-medium text-primary-foreground hover:bg-primary/90"
			@click="view.retry()"
		>
			{{ m.common_retry() }}
		</button>
	</div>
	<slot v-else :data="view.data" :stale="view.stale" :cached-at="view.cachedAt" />
</template>
